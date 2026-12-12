/**
 * The Converge IFC connector's interface side: the account, the projects, their IFC files and versions, a send and a
 * fetch. The IFC is made and read by Lapin's own export and import; the engine's `convergeifc.*` queries only carry files.
 *
 * The token never goes into a file Lapin writes: on the desktop it is kept in the system's secure store (SDK
 * `writeSecret`, under `ext:convergeifc:<server>`), read from there when a dialog opens and handed to the engine, which
 * holds it in memory for the session (`convergeifc.setAccount`). Only the server's address, the last project and file
 * chosen, and where each file was last saved are remembered as settings.
 */

import { create } from 'zustand';
import sdk, { beginProgress, call, deleteSecret, endProgress, isDesktop, notify, openIfcImport, readSecret, t, useUi, writeSecret } from '@lapin/sdk';

export interface ConvergeAccount { server: string; name?: string | null; email?: string | null }
export interface ConvergeProject { id: string; code: string; name: string; canUpload: boolean; roles: string[] }
export interface ConvergeWorkspace { id: string; name: string; isDefault: boolean; canCreate: boolean }
export interface ConvergeFile { id: string; fileName: string; versionNo: number; revisionCode: string; status: string; sha256: string; sizeBytes: number; updatedAt?: string | null }
export interface ConvergeVersion { versionNo: number; revisionCode: string; sha256: string; sizeBytes: number; uploadedAt?: string | null; uploadedBy?: string | null; isCurrent: boolean }
export interface ConvergeSent { id: string; fileName: string; versionNo: number; revisionCode: string; sha256: string; created: boolean; unchanged: boolean }
export interface ConvergeFetched { path: string; fileName: string; sha256: string; versionNo: number; revisionCode: string }

/** The choice of a new file in the Send dialog (its "New file" toggle). */
export const NEW_FILE = '__new__';

const KEY = { server: 'lapin.convergeifc.server', project: 'lapin.convergeifc.project', file: 'lapin.convergeifc.file' };
const read = (k: string): string | null => { try { return localStorage.getItem(k); } catch { return null; } };
const write = (k: string, v: string) => { try { localStorage.setItem(k, v); } catch { /* this session only */ } };

/** A server's address (the engine's ConvergeServer.ServerOf): https when none is said, no path, no trailing slash. There is no default. */
export function serverOf(text: string | null | undefined): string {
  let s = (text ?? '').trim();
  if (!s) return '';
  if (!s.includes('://')) s = `https://${s}`;
  try {
    const u = new URL(s);
    if (u.protocol !== 'http:' && u.protocol !== 'https:') return s;
    return `${u.protocol}//${u.host}`;
  } catch { return s; }
}

/**
 * The Converge IFC server this extension is made for: the sign-in offers it (a button fills it in) and opens its sign-up and
 * token pages while no other address is given. It is never filled in unasked: a firm's own server is as good.
 */
export const CONVERGE_SERVER = 'https://next.converge.ing';

/** The address the sign-in's links open: the one typed, else the Converge IFC server. */
export const pageServer = (typed: string) => serverOf(typed) || CONVERGE_SERVER;

/** A server's sign-up page or its API tokens page in the system's browser (the engine opens these two only). */
export const openPage = (server: string, page: 'signup' | 'tokens') => ask('convergeifc.openPage', { server: pageServer(server), page });

/** The secure store's key for a server's token. */
export const secretKey = (server: string) => `convergeifc:${serverOf(server)}`;

/** What Send may add a version to: the .ifc files (what it sends is one). */
export const sendable = (files: ConvergeFile[]) => files.filter((f) => /\.ifc$/i.test(f.fileName));
/** A file takes a new version only while it is work in progress: the server refuses an issued one. */
export const issued = (file: ConvergeFile | undefined) => !!file && file.status !== 'WIP';
/** What Send says of an issued file. */
export const ISSUED = 'This file has been issued on the server (it is not work in progress). Start a new revision of it there, then send.';
/** What Get can open: .ifc, and .ifczip (unpacked on the way). */
export const gettable = (files: ConvergeFile[]) => files.filter((f) => /\.ifc(zip)?$/i.test(f.fileName));

/** A new file's name as it is sent: what was typed, ending in .ifc. */
export function ifcName(text: string): string {
  const s = text.trim();
  if (!s) return '';
  return /\.ifc$/i.test(s) ? s : `${s.replace(/\.ifczip$/i, '')}.ifc`;
}

/**
 * The file a Send starts on: the one sent to last in this project, else the one already holding the new file's name
 * (a second file of that name would be refused), else a new one.
 */
export function sendTarget(files: ConvergeFile[], last: string | null, name: string): string {
  if (last && files.some((f) => f.id === last)) return last;
  const same = files.find((f) => f.fileName.toLowerCase() === ifcName(name).toLowerCase());
  return same?.id ?? NEW_FILE;
}

/** Whether the token can be remembered here (the desktop app's secure store). */
export const canRemember = () => isDesktop();

export const readToken = (server: string): Promise<string | null> => readSecret(secretKey(server));

const ask = <T>(name: string, args: Record<string, unknown> = {}, long = false) =>
  call<T>('doc.query', { name, args }, { long });

interface ConvergeState {
  account: ConvergeAccount | null;
  /** The server the dialog shows: the last one signed in to, else none. */
  server: string;
  /** The last project and file sent to or fetched from, chosen again next time. */
  project: string | null;
  file: string | null;
}

export const useConverge = create<ConvergeState>(() => ({
  account: null,
  server: read(KEY.server) ?? '',
  project: read(KEY.project),
  file: read(KEY.file),
}));

function chose(project: string, file: string) {
  write(KEY.project, project);
  write(KEY.file, file);
  useConverge.setState({ project, file });
}

/** The account the engine holds, else signs in with the token kept for the server shown (desktop): null when there is none. */
export async function restore(): Promise<ConvergeAccount | null> {
  const held = await ask<ConvergeAccount[]>('convergeifc.accounts').catch(() => []);
  if (held.length > 0) { useConverge.setState({ account: held[0], server: held[0].server }); return held[0]; }
  const server = useConverge.getState().server;
  if (!server) return null;
  const token = await readToken(server);
  if (!token) return null;
  try { return await signIn(server, token, false); } catch { return null; }
}

/**
 * Signs in (the token checked by the server); kept in the secure store when `remember` and on the desktop. A store that
 * does not take it is told, and the session is signed in all the same.
 */
export async function signIn(server: string, token: string, remember: boolean): Promise<ConvergeAccount> {
  const account = await ask<ConvergeAccount>('convergeifc.setAccount', { server: serverOf(server), token: token.trim() });
  write(KEY.server, account.server);
  useConverge.setState({ account, server: account.server });
  if (remember) {
    await writeSecret(secretKey(account.server), token.trim())
      .catch((e) => notify(`${t('Signed in, but the token could not be kept on this computer.')} ${message(e)}`));
  }
  return account;
}

/**
 * Signs out: the secure store forgets the token, then the engine the account. When either fails the account stays shown,
 * to be signed out again: a token still kept would sign it back in.
 */
export async function signOut(): Promise<void> {
  const server = useConverge.getState().account?.server ?? useConverge.getState().server;
  await deleteSecret(secretKey(server));
  await ask('convergeifc.forgetAccount');
  useConverge.setState({ account: null });
}

/** An error as it reads: the engine's are Errors, the shell's are text. */
export const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export const listProjects = () => ask<ConvergeProject[]>('convergeifc.projects');
/** The account's workspaces; canCreate: it may make projects there. */
export const listWorkspaces = () => ask<ConvergeWorkspace[]>('convergeifc.workspaces');
/** A new project on the server; the account becomes its information manager and an author. */
export const createProject = (code: string, name: string, workspaceId: string) =>
  ask<ConvergeProject>('convergeifc.createProject', { code, name, ...(workspaceId ? { workspaceId } : {}) });

/** A project's code as the server takes it: 2 to 8 letters or digits, in capitals. */
export const isProjectCode = (code: string) => /^[A-Za-z0-9]{2,8}$/.test(code.trim());
/** A code proposed from a name: its letters and digits, in capitals, the first eight (none when fewer than two). */
export const codeOf = (name: string) => {
  const c = name.normalize('NFD').replace(/[^A-Za-z0-9]/g, '').toUpperCase().slice(0, 8);
  return c.length >= 2 ? c : '';
};
export const listFiles = (projectId: string) => ask<ConvergeFile[]>('convergeifc.files', { projectId });
export const listVersions = (containerId: string) => ask<ConvergeVersion[]>('convergeifc.versions', { containerId });

/** The picture the server keeps of a model (its viewer's, of the newest version that has one) as a data URL, or null. */
export const modelPreview = async (containerId: string) => (await ask<{ image: string | null }>('convergeifc.preview', { containerId })).image;

const cancel = () => { void call('cancel.long').catch(() => undefined); };

export interface SendArgs { projectId: string; /** The file to add a version to, or NEW_FILE. */ fileId: string; /** The new file's name. */ name: string; schema: string }

/** The arguments of convergeifc.send for the IFC made at `path`; the engine removes it once it is done with it. */
export function sendArgs(a: SendArgs, path: string): Record<string, unknown> {
  return { projectId: a.projectId, path, discard: true, ...(a.fileId === NEW_FILE ? { fileName: ifcName(a.name) } : { containerId: a.fileId }) };
}

/** The project exported as IFC to a file of the connector's own, then sent: a new file, or a new version of one. */
export async function sendToServer(a: SendArgs): Promise<ConvergeSent> {
  beginProgress('Sending to Converge IFC', 'Making the IFC', cancel);
  let path: string | null = null;
  try {
    path = (await ask<{ path: string }>('convergeifc.tempPath', { name: ifcName(a.name) || 'model.ifc' })).path;
    await call('project.exportIfc', { schema: a.schema, entourage: true, path }, { long: true });
    const sent = await ask<ConvergeSent>('convergeifc.send', sendArgs(a, path), true);
    path = null;
    chose(a.projectId, sent.id);
    return sent;
  } finally {
    // An export or a send that failed leaves no file behind.
    if (path) await ask('convergeifc.discard', { path }).catch(() => undefined);
    endProgress();
  }
}

/** The Lapin file's name kept with an IFC file (the engine's ConvergeNative.FileName): <model>.lapin. */
export function nativeName(ifcFileName: string): string {
  const base = ifcFileName.replace(/\\/g, '/').split('/').pop() ?? '';
  const stem = base.replace(/\.ifczip$/i, '').replace(/\.ifc$/i, '');
  return `${stem || 'model'}.lapin`;
}

const NATIVE_KEY = 'lapin.convergeifc.native';
/** Whether Send also sends the project's own file: on until the user turns it off. */
export const nativeChosen = (): boolean => read(NATIVE_KEY) !== 'off';
export const keepNativeChoice = (on: boolean) => write(NATIVE_KEY, on ? 'on' : 'off');

/** What became of the project's own file sent with the model. */
export interface NativeSent { id: string; fileName: string; revisionCode: string; created: boolean; unchanged: boolean }

/**
 * The project as a Lapin file (project.saveBytes: the project stays as it is, bound to no other file) sent next to the IFC just sent,
 * as <model>.lapin, a new version of the one sent before. Sent after the IFC: the server's upload times tell which goes with which.
 */
export async function sendNativeToServer(projectId: string, sent: ConvergeSent): Promise<NativeSent> {
  beginProgress('Sending to Converge IFC', 'Saving the Lapin file', cancel);
  try {
    const fileName = nativeName(sent.fileName);
    const saved = await call<{ data: string }>('project.saveBytes', { name: fileName }, { long: true });
    return await ask<NativeSent>('convergeifc.sendNative', { projectId, fileName, data: saved.data }, true);
  } finally { endProgress(); }
}

/** A floor plan or section of the project that Send can carry along as DXF; problem: why it will be sent but not placed in the model. */
export interface DrawingView { id: string; name: string; kind: 'plan' | 'section'; storey?: string | null; problem?: string | null }
/** What became of one drawing sent with the model. */
export interface DrawingSent { view: string; name?: string; fileName?: string; id?: string; revisionCode?: string; unchanged?: boolean; placed?: boolean; note?: string | null; error?: string | null }

export const listDrawings = () => ask<DrawingView[]>('convergeifc.drawings');

const drawingsKey = (path: string | null) => `lapin.convergeifc.drawings:${path ?? ''}`;
/** The plans and sections chosen last time for this Lapin project (by its file), sent again by default. */
export const chosenDrawings = (path: string | null): string[] => { try { return JSON.parse(read(drawingsKey(path)) ?? '[]') as string[]; } catch { return []; } };
export const keepDrawings = (path: string | null, ids: string[]) => write(drawingsKey(path), JSON.stringify(ids));

/** The views as DXF, sent to the project and placed in the model just sent (`sent`): one result each. */
export async function sendDrawings(projectId: string, sent: ConvergeSent, views: string[]): Promise<DrawingSent[]> {
  beginProgress('Sending drawings', 'Writing and sending the drawings', cancel);
  try { return await ask<DrawingSent[]>('convergeifc.sendDrawings', { projectId, modelId: sent.id, modelFileName: sent.fileName, views }, true); }
  finally { endProgress(); }
}

export interface GetArgs { projectId: string; file: ConvergeFile; versionNo: number }

/**
 * The list with the file a send made, or added to, as it now stands (work in progress after a new version): chosen at
 * once, whether the server's list comes afterwards or not.
 */
export function withSent(files: ConvergeFile[], sent: ConvergeSent): ConvergeFile[] {
  const was = files.find((f) => f.id === sent.id);
  const now: ConvergeFile = {
    sizeBytes: 0, ...was, id: sent.id, fileName: sent.fileName, versionNo: sent.versionNo, revisionCode: sent.revisionCode,
    sha256: sent.sha256, status: sent.unchanged && was ? was.status : 'WIP',
  };
  return was ? files.map((f) => (f.id === sent.id ? now : f)) : [...files, now];
}

/** The Lapin file that goes with a version of an IFC file, when the server has one (a send of this extension made it). */
export interface NativeFound { id: string; fileName: string; versionNo: number; revisionCode: string }
export const findNative = (projectId: string, containerId: string, versionNo: number) =>
  ask<NativeFound | null>('convergeifc.nativeFor', { projectId, containerId, versionNo });

/**
 * The original Lapin file downloaded, its checksum checked, and kept in the folder of its server file; its path. Lapin's SDK has no
 * call that opens a project in the open window (the app resets the window's panes and views itself), so the dialog offers to open
 * it in a new Lapin window (openNative) or to show it in the folder, and the project open here stays as it is.
 */
export async function getNativeFromServer(n: NativeFound): Promise<string> {
  const target = (await ask<{ path: string }>('convergeifc.keptPath', { containerId: n.id, fileName: n.fileName })).path;
  beginProgress('Getting from Converge IFC', 'Downloading the Lapin file', cancel);
  let got: ConvergeFetched;
  try { got = await ask<ConvergeFetched>('convergeifc.fetch', { containerId: n.id, versionNo: n.versionNo, path: target }, true); }
  finally { endProgress(); }
  return got.path;
}

/** Opens a project file in the window it is called from: SDK 1.4's `openProject`. */
export type OpenHere = (path: string) => Promise<boolean>;
/** The SDK's `openProject` when this Lapin has it (SDK 1.4 or newer), else null: read from the object, not imported, so one package runs on both. */
export const openerOf = (api: unknown): OpenHere | null => {
  const f = (api as { openProject?: unknown } | null | undefined)?.openProject;
  return typeof f === 'function' ? (f as OpenHere) : null;
};
export const canOpenHere = () => openerOf(sdk) !== null;
/**
 * The original Lapin file opened in this window, as File → Open does (unsaved work asked about first): true when it opened, and the
 * dialog closes; false when the user kept the open project or it did not open (Lapin says why).
 */
export async function openNativeHere(path: string): Promise<boolean> {
  const open = openerOf(sdk);
  if (!open) return false;
  const opened = await open(path);
  if (opened) useUi.setState({ dialog: null });
  return opened;
}

/** The original Lapin file opened in a new Lapin window; the project open here is left as it is. */
export const openNative = (path: string) => ask('convergeifc.openNative', { path });
/** A file this connector kept, shown in the file manager. */
export const revealFile = (path: string) => ask('convergeifc.reveal', { path });

/** A link of the project (link.list), as far as a fetch needs it. */
export interface LinkInfo { id: string; name: string; path?: string | null }

/** The link that reads the file at `path`, if the project has one (Windows names a file whatever the slashes and the case). */
export function linkOf(links: LinkInfo[], path: string): LinkInfo | undefined {
  const plain = (p: string) => (/^[a-z]:|^\\\\/i.test(p) ? p.replace(/\\/g, '/').toLowerCase() : p);
  return links.find((l) => !!l.path && plain(l.path) === plain(path));
}

/** What Get asks before it saves over a file the project links. */
export const overLink = (name: string) => `The project links this file as „${name}”. Replace it with the version you are getting and read the link again?`;

/**
 * A version fetched and handed to the IFC import, where the user chooses how it comes in. On the desktop it is kept, without a
 * save box, in the engine's folder for that server file (convergeifc.keptPath), the same for every version, since a link keeps
 * reading that file; elsewhere the engine keeps it in a file of its own. Fetched over a file the project already links, which
 * is asked first, that link is read again instead (one step to undo), so the model is not linked twice. False when the user
 * kept the linked file.
 */
export async function getFromServer(a: GetArgs): Promise<boolean> {
  let target: string | null = null;
  if (isDesktop()) {
    target = (await ask<{ path: string }>('convergeifc.keptPath', { containerId: a.file.id, fileName: a.file.fileName })).path;
    // The link's model follows the file, and undo does not bring the old file back: asked before anything is fetched.
    const over = linkOf(await ask<LinkInfo[]>('link.list'), target);
    if (over && !globalThis.confirm(t(overLink(over.name)))) return false;
  }
  beginProgress('Getting from Converge IFC', 'Downloading from the server', cancel);
  let got: ConvergeFetched;
  try {
    got = await ask<ConvergeFetched>('convergeifc.fetch', { containerId: a.file.id, versionNo: a.versionNo, ...(target ? { path: target } : {}) }, true);
  } finally { endProgress(); }
  chose(a.projectId, a.file.id);
  const linked = target ? linkOf(await ask<LinkInfo[]>('link.list'), got.path) : undefined;
  if (linked) {
    beginProgress(`Reading ${linked.name}`, 'Reading the file');
    try {
      await call('project.reloadLink', { id: linked.id }, { long: true });
      notify(`${linked.name} read again.`);
      useUi.setState({ dialog: null });
    } finally { endProgress(); }
    return true;
  }
  await openIfcImport({ name: got.path.split(/[\\/]/).pop() ?? got.fileName, path: got.path });
  return true;
}

/** What a send of the remarks did on the server (convergeifc.sendIssues). */
export interface IssuesSent { created: number; updated: number; unchanged: number; newerOnServer: number; comments: number; viewpoints: number; refused: { title: string; reason: string }[] }
/** What Lapin's BCF import did with the server's issues (project.importBcf). */
export interface IssuesGot { topics: number; added: number; updated: number }

/** How many remarks the project has, and how many of them are open (Lapin's remarks.list). */
export async function countRemarks(): Promise<{ all: number; open: number }> {
  const r = await call<{ remarks?: { open?: boolean }[] }>('doc.query', { name: 'remarks.list', args: {} }).catch(() => ({ remarks: [] }));
  const list = r.remarks ?? [];
  return { all: list.length, open: list.filter((x) => x.open).length };
}

/**
 * The project's remarks and the server project's issues brought together: the remarks sent first (new topics made, fields changed
 * here after the server's last change, comments and viewpoints the server lacks), then the server's issues read back into the
 * remarks by Lapin's BCF import (one step to undo). `send` false: only got.
 */
export async function syncIssues(projectId: string, send: boolean): Promise<{ sent: IssuesSent | null; got: IssuesGot }> {
  beginProgress('BCF topics on Converge IFC', send ? 'Sending the topics' : 'Getting the topics', cancel);
  let path: string | null = null;
  try {
    const sent = send ? await ask<IssuesSent>('convergeifc.sendIssues', { projectId }, true) : null;
    path = (await ask<{ path: string }>('convergeifc.issuesFile', { projectId }, true)).path;
    const r = await call<Partial<IssuesGot>>('project.importBcf', { path }, { long: true });
    return { sent, got: { topics: r.topics ?? 0, added: r.added ?? 0, updated: r.updated ?? 0 } };
  } finally {
    if (path) await ask('convergeifc.discard', { path }).catch(() => undefined);
    endProgress();
  }
}
