#!/usr/bin/env node
// The extension's package: node scripts/pack.mjs --lapin-pro <checkout> --out <dir> writes <dir>/<contents.file> (and
// beside it <id>-<version>.json, the manifest with the package's SHA-256, for Lapin's developer mode). Deterministic: the
// same commit gives the same bytes (a deterministic dotnet build, a zip stored without compression, fixed dates and order).
// Run setup.mjs first.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const arg = (name) => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : null; };
const lapinPro = arg('--lapin-pro') && resolve(arg('--lapin-pro')).replaceAll('\\', '/');
const out = arg('--out') && resolve(arg('--out'));
if (!lapinPro || !out) throw new Error('node scripts/pack.mjs --lapin-pro <checkout> --out <dir>');

const manifest = JSON.parse(readFileSync(join(root, 'manifest.json'), 'utf8'));
const work = mkdtempSync(join(tmpdir(), 'convergeifc-'));
const sha256 = (b) => createHash('sha256').update(b).digest('hex');

// ---------------------------------------------------------------- the engine half
const catalogue = join(work, 'Lapin.catalogue.json');
execFileSync('node', [join(lapinPro, 'scripts', 'command-catalogue.mjs'), '--root', join(root, 'engine'), '--out', catalogue], { stdio: 'inherit' });
const bin = join(work, 'engine');
execFileSync('dotnet', ['build', join(root, 'engine', 'Lapin.ConvergeIfc', 'Lapin.ConvergeIfc.csproj'), '-c', 'Release', '-o', bin, '-nologo', '-v', 'q',
  `-p:LapinPro=${lapinPro}`, `-p:CommandCatalogue=${catalogue}`, '-p:Deterministic=true', '-p:ContinuousIntegrationBuild=true',
  '-p:DebugType=none', '-p:DebugSymbols=false', '-p:IncludeSourceRevisionInInformationalVersion=false',
  // Only this module's assembly goes into the package: Lapin's native geometry library (manifold, cmake and g++) is not built.
  '-p:LapinMakeManifold=false'], { stdio: 'inherit' });

// ---------------------------------------------------------------- the interface half
const ui = join(work, 'ui');
const kit = await import(pathToFileURL(join(lapinPro, 'ui', 'extension-kit', 'vite.mjs')).href);
await kit.buildPlugin({ root: join(root, 'ui'), entry: 'src/plugin.tsx', outDir: ui, i18n: 'i18n' });

// ---------------------------------------------------------------- the package
// Text files with LF line endings, whatever the checkout made of them.
const text = (file) => Buffer.from(readFileSync(file, 'utf8').replaceAll('\r\n', '\n'), 'utf8');
const files = new Map([
  ['manifest.json', text(join(root, 'manifest.json'))],
  ['module.json', text(join(root, 'module.json'))],
  ['LICENSE.txt', text(join(root, 'LICENSE.txt'))],
  [`engine/${manifest.engine.assembly}`, readFileSync(join(bin, manifest.engine.assembly))],
  ['ui/plugin.js', text(join(ui, 'plugin.js'))],
  ...readdirSync(join(ui, 'i18n')).sort().map((f) => [`ui/i18n/${f}`, text(join(ui, 'i18n', f))]),
]);
const byName = ([a], [b]) => (a < b ? -1 : a > b ? 1 : 0);
files.set('FILES.sha256', Buffer.from([...files].sort(byName).map(([p, d]) => `${sha256(d)} ${d.length} ${p}\n`).join(''), 'utf8'));

const CRC = new Uint32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
const crc32 = (b) => { let c = 0xffffffff; for (const x of b) c = CRC[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };

function zip(entries) {
  const DATE = ((2026 - 1980) << 9) | (1 << 5) | 1; // 1 January 2026, 00:00
  const parts = [], central = [];
  let offset = 0;
  for (const [name, data] of entries) {
    const n = Buffer.from(name, 'utf8'), crc = crc32(data);
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0); local.writeUInt16LE(20, 4); local.writeUInt16LE(0, 10); local.writeUInt16LE(DATE, 12);
    local.writeUInt32LE(crc, 14); local.writeUInt32LE(data.length, 18); local.writeUInt32LE(data.length, 22); local.writeUInt16LE(n.length, 26);
    const dir = Buffer.alloc(46);
    dir.writeUInt32LE(0x02014b50, 0); dir.writeUInt16LE(20, 4); dir.writeUInt16LE(20, 6); dir.writeUInt16LE(0, 12); dir.writeUInt16LE(DATE, 14);
    dir.writeUInt32LE(crc, 16); dir.writeUInt32LE(data.length, 20); dir.writeUInt32LE(data.length, 24); dir.writeUInt16LE(n.length, 28);
    dir.writeUInt32LE(offset, 42);
    parts.push(local, n, data);
    central.push(dir, n);
    offset += local.length + n.length + data.length;
  }
  const size = central.reduce((s, b) => s + b.length, 0);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(entries.length, 8); end.writeUInt16LE(entries.length, 10);
  end.writeUInt32LE(size, 12); end.writeUInt32LE(offset, 16);
  return Buffer.concat([...parts, ...central, end]);
}

const bytes = zip([...files].sort(byName));
mkdirSync(out, { recursive: true });
writeFileSync(join(out, manifest.contents.file), bytes);
const dev = { ...manifest, package: { url: `https://example.invalid/${manifest.contents.file}`, sha256: sha256(bytes), size: bytes.length } };
writeFileSync(join(out, `${manifest.id}-${manifest.version}.json`), `${JSON.stringify(dev, null, 2)}\n`);
rmSync(work, { recursive: true, force: true });
console.log(`${manifest.contents.file}: ${bytes.length} bytes, sha256 ${sha256(bytes)}`);
