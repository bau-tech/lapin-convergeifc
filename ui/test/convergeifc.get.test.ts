import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getFromServer, overLink, type ConvergeFile } from '../src/convergeifc';

// Get with the engine (its kept place for the file) and the question stood in for: what is asked, and what is then fetched.
const said = vi.hoisted(() => ({ calls: [] as string[], asked: [] as unknown[], answer: true, place: 'C:\\Models\\Hall.ifc' as string }));

vi.mock('@lapin/sdk', () => ({
  call: async (method: string, params: { name?: string; args?: { path?: string } } = {}) => {
    const what = method === 'doc.query' ? params.name! : method;
    said.calls.push(what);
    if (what === 'link.list') return [{ id: 'l1', name: 'Hall', path: 'C:\\Models\\Hall.ifc' }];
    if (what === 'convergeifc.keptPath') return { path: said.place };
    if (what === 'convergeifc.fetch') return { path: params.args!.path, fileName: 'Hall.ifc', sha256: '', versionNo: 2, revisionCode: 'P01.2' };
    return {};
  },
  isDesktop: () => true,
  beginProgress: () => undefined,
  endProgress: () => undefined,
  openIfcImport: async () => { said.calls.push('survey'); },
  notify: () => undefined,
  t: (s: string) => s,
  useUi: { setState: () => undefined },
  readSecret: async () => null,
  writeSecret: async () => true,
  deleteSecret: async () => undefined,
}));
vi.stubGlobal('confirm', (text: string) => { said.asked.push(text); return said.answer; });

const file: ConvergeFile = { id: 'c1', fileName: 'Hall.ifc', versionNo: 2, revisionCode: 'P01.2', status: 'WIP', sha256: '', sizeBytes: 1 };
const get = () => getFromServer({ projectId: 'p', file, versionNo: 2 });

describe('Get from Converge IFC', () => {
  beforeEach(() => { said.calls = []; said.asked = []; said.answer = true; said.place = 'C:\\Models\\Hall.ifc'; });

  it('asks before it saves over a file the project links, and fetches nothing when told no', async () => {
    said.answer = false;
    expect(await get()).toBe(false);
    expect(said.asked).toEqual([overLink('Hall')]);
    expect(said.calls).toEqual(['convergeifc.keptPath', 'link.list']);
  });

  it('fetches over the linked file and reads the link again when told yes', async () => {
    expect(await get()).toBe(true);
    expect(said.asked).toHaveLength(1);
    expect(said.calls).toContain('convergeifc.fetch');
    expect(said.calls).toContain('project.reloadLink');
    expect(said.calls).not.toContain('survey');
  });

  it('opens no save box: the file goes to the place the engine keeps for it', async () => {
    said.place = 'C:\Kept\c1\House.ifc';
    await get();
    expect(said.calls.slice(0, 2)).toEqual(['convergeifc.keptPath', 'link.list']);
  });

  it('asks nothing for a place no link reads, and opens the import', async () => {
    said.place = 'C:\\Models\\House.ifc';
    expect(await get()).toBe(true);
    expect(said.asked).toEqual([]);
    expect(said.calls).toContain('survey');
    expect(said.calls).not.toContain('project.reloadLink');
  });
});
