import { readdirSync, readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { codeOf, gettable, ifcName, isProjectCode, ISSUED, issued, linkOf, NEW_FILE, overLink, secretKey, sendable, CONVERGE_SERVER, pageServer, sendArgs, nativeName, openerOf, sendTarget, serverOf, withSent, type ConvergeFile } from '../src/convergeifc';

const file = (id: string, fileName: string): ConvergeFile => ({ id, fileName, versionNo: 1, revisionCode: 'P01.1', status: 'WIP', sha256: '', sizeBytes: 1 });

const folder = new URL('../i18n/', import.meta.url);
const LANGUAGES = ['da', 'de', 'el', 'es', 'fr', 'it', 'lo', 'lt', 'pl', 'pt', 'ro', 'ru', 'sv', 'th', 'uk', 'zh'];
type Table = { phrases: Record<string, string>; patterns: [string, string][] };
const table = (lang: string): Table => JSON.parse(readFileSync(new URL(`${lang}.json`, folder), 'utf8')) as Table;
const translates = (t: Table, s: string) => t.phrases[s] != null || t.patterns.some(([re]) => new RegExp(re).test(s));

describe('the Converge IFC connector', () => {
  it('has a phrase table for every language of Lapin, with its menu entries, titles and notices', () => {
    expect(readdirSync(folder).sort()).toEqual(LANGUAGES.map((l) => `${l}.json`));
    const said = ['Converge IFC: Send…', 'Converge IFC: Get…', 'Send to Converge IFC', 'Get from Converge IFC', 'Send as', 'New file', 'New version', 'New project', 'Code', 'Create', 'Workspace', 'Drawings', 'Plans and sections go with the model as DXF and are placed in it on the server.', 'Floor plan', 'Section', 'placed in the model', 'sent, not placed', 'Sending drawings', 'Converge IFC: BCF topics…', 'Use the Converge IFC server', 'No account yet?', 'Sign up', 'Make a token', 'BCF topics on Converge IFC', 'Topics here', 'Sync', 'Get only', 'Sent:', 'Got:', 'changed later on the server: theirs kept.', 'BCF topics synced with Converge IFC.', 'Sending topics', 'Get…', 'Downloading from the server', 'Uploading to the server',
      'Make a token on the server, in the account menu under API tokens. Lapin never writes it into the project, its settings or a report.',
      'Not signed out: try again.', overLink('Hall'), 'Signed in, but the token could not be kept on this computer.', ISSUED,
      'Sent: Hall.ifc, now at P01.2.', 'Nothing sent: Hall.ifc is already like this on the server, at P01.2.',
      'Also send the Lapin file', 'Original Lapin file: nothing lost', 'The IFC, imported', 'Saving the Lapin file', 'Downloading the Lapin file',
      'The Lapin file is the whole project, with its history: everyone who can read this server project can download it.',
      'The original Lapin file is saved here:', 'Open in this window', 'An original Lapin file is on the server for this version.', 'There is no Lapin file on the server for this version: the IFC is imported.', 'Open in a new Lapin window', 'Show in folder'];
    for (const lang of LANGUAGES) expect(said.filter((s) => !translates(table(lang), s)), lang).toEqual([]);
  });

  it('sends a new version only to a file that is work in progress', () => {
    expect(issued(undefined)).toBe(false);
    expect(issued(file('a', 'A.ifc'))).toBe(false);
    for (const status of ['Shared', 'Published', 'Archived']) expect(issued({ ...file('a', 'A.ifc'), status })).toBe(true);
  });

  it('takes a server by its address alone, with no default, as the engine does', () => {
    expect(serverOf('')).toBe('');
    expect(serverOf(' cde.firm.ro/ ')).toBe('https://cde.firm.ro');
    expect(serverOf('http://127.0.0.1:8090/api/v1')).toBe('http://127.0.0.1:8090');
    expect(secretKey('cde.firm.ro/')).toBe('convergeifc:https://cde.firm.ro');
  });

  it('opens the sign-up and token pages of the server typed, else of the Converge IFC server', () => {
    expect(CONVERGE_SERVER).toBe('https://next.converge.ing');
    expect(pageServer('')).toBe(CONVERGE_SERVER);
    expect(pageServer('  ')).toBe(CONVERGE_SERVER);
    expect(pageServer('cde.firm.ro/')).toBe('https://cde.firm.ro');
  });

  it('sends only to .ifc files and opens .ifc and .ifczip ones', () => {
    const all = [file('a', 'A.ifc'), file('b', 'B.IFCZIP'), file('c', 'C.ifcx')];
    expect(sendable(all).map((f) => f.id)).toEqual(['a']);
    expect(gettable(all).map((f) => f.id)).toEqual(['a', 'b']);
  });

  it('names a new file .ifc', () => {
    expect(ifcName(' Hall ')).toBe('Hall.ifc');
    expect(ifcName('Hall.IFC')).toBe('Hall.IFC');
    expect(ifcName('Hall.ifczip')).toBe('Hall.ifc');
    expect(ifcName('Hall v1.2')).toBe('Hall v1.2.ifc');
    expect(ifcName('  ')).toBe('');
  });

  it('starts a send on the file sent to last, else on the one holding the name, else on a new one', () => {
    const files = [file('a', 'Other.ifc'), file('b', 'Hall.ifc')];
    expect(sendTarget(files, 'a', 'Hall.ifc')).toBe('a');
    expect(sendTarget(files, 'gone', 'hall')).toBe('b');
    expect(sendTarget(files, null, 'House.ifc')).toBe(NEW_FILE);
  });

  it('lists the file a send made, or added a version to, before the server\'s list comes', () => {
    const files = [{ ...file('a', 'A.ifc'), status: 'Shared' }];
    const sent = { id: 'b', fileName: 'Hall.ifc', versionNo: 1, revisionCode: 'P01.1', sha256: 's', created: true, unchanged: false };
    expect(withSent(files, sent).map((f) => [f.id, f.fileName, f.revisionCode, f.status])).toEqual([['a', 'A.ifc', 'P01.1', 'Shared'], ['b', 'Hall.ifc', 'P01.1', 'WIP']]);
    const revised = { ...sent, id: 'a', fileName: 'A.ifc', versionNo: 2, revisionCode: 'P01.2', created: false };
    expect(withSent(files, revised)).toEqual([{ ...files[0], versionNo: 2, revisionCode: 'P01.2', sha256: 's', status: 'WIP' }]);
    expect(withSent(files, { ...revised, unchanged: true })[0].status).toBe('Shared');
  });

  it('finds the link that reads the file a version is saved over', () => {
    const links = [{ id: 'l0', name: 'Scan', path: null }, { id: 'l1', name: 'Hall', path: 'C:\\Models\\Hall.ifc' }, { id: 'l2', name: 'Site', path: '/home/a/Site.ifc' }];
    expect(linkOf(links, 'c:/models/HALL.ifc')?.id).toBe('l1');
    expect(linkOf(links, '/home/a/Site.ifc')?.id).toBe('l2');
    expect(linkOf(links, '/home/a/site.ifc')).toBeUndefined();
    expect(linkOf(links, 'C:\\Models\\House.ifc')).toBeUndefined();
  });

  it('asks the engine for a new file by its name, or a new version of a file, and has the made IFC removed', () => {
    const a = { projectId: 'p', name: ' Hall ', schema: 'IFC4' };
    expect(sendArgs({ ...a, fileId: NEW_FILE }, 'x.ifc')).toEqual({ projectId: 'p', path: 'x.ifc', discard: true, fileName: 'Hall.ifc' });
    expect(sendArgs({ ...a, fileId: 'c1' }, 'x.ifc')).toEqual({ projectId: 'p', path: 'x.ifc', discard: true, containerId: 'c1' });
  });
});

describe('the turning model picture', () => {
  it('shows the first frame when the mouse is away, and the frame under the mouse across the strip', async () => {
    const { turnFrame, TURN_FRAMES } = await import('../src/ModelPreview');
    expect(TURN_FRAMES).toBe(24);
    expect(turnFrame(null)).toBe(0);
    expect(turnFrame(0)).toBe(0);
    expect(turnFrame(0.5)).toBe(12);
    expect(turnFrame(1)).toBe(23);
    expect(turnFrame(1.2)).toBe(23);
    expect(turnFrame(-0.1)).toBe(0);
    expect(turnFrame(0.7, 1)).toBe(0);
  });
});

describe('a new project on the server', () => {
  it("proposes a code from the Lapin project's name, as the server takes codes", () => {
    expect(codeOf('Villa Müller 2')).toBe('VILLAMUL');
    expect(codeOf('Hall')).toBe('HALL');
    expect(codeOf('A')).toBe('');
    expect(codeOf('Ωμέγα')).toBe('');
    expect(isProjectCode('VILLA2')).toBe(true);
    for (const bad of ['A', 'TOOLONGCODE', 'A-B', '']) expect(isProjectCode(bad), bad).toBe(false);
  });

  it('names the Lapin file kept with an IFC like the engine does', () => {
    expect(nativeName('Haus.ifc')).toBe('Haus.lapin');
    expect(nativeName('Haus.IFCZIP')).toBe('Haus.lapin');
    expect(nativeName('Haus v2.ifc')).toBe('Haus v2.lapin');
    expect(nativeName('x/y/Haus.ifc')).toBe('Haus.lapin');
    expect(nativeName('.ifc')).toBe('model.lapin');
  });

  it("opens a project in this window only when this Lapin has SDK 1.4's openProject", () => {
    const open = () => Promise.resolve(true);
    expect(openerOf({ openProject: open })).toBe(open);
    expect(openerOf({})).toBeNull();
    expect(openerOf({ openProject: 'no' })).toBeNull();
    expect(openerOf(undefined)).toBeNull();
  });
});
