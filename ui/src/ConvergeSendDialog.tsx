/**
 * File → Collaborate → Converge IFC: Send…: the project exported as IFC and sent to a project of
 * a Converge IFC server, as a new file or a new version of one it holds. What it made is said with its revision.
 */

import { useEffect, useState } from 'react';
import { useUi, useSession, projectTitle } from '@lapin/sdk';
import { X } from 'lucide-react';
import { backdropClose } from './backdrop';
import { chosenDrawings, codeOf, createProject, isProjectCode, ISSUED, issued, keepDrawings, keepNativeChoice, listDrawings, listFiles, listWorkspaces, nativeChosen, NEW_FILE, sendDrawings, sendNativeToServer, sendable, sendTarget, sendToServer, useConverge, withSent, type ConvergeFile, type ConvergeSent, type ConvergeWorkspace, type DrawingSent, type DrawingView, type NativeSent } from './convergeifc';
import { TurntablePreview, useModelPreview } from './ModelPreview';
import { message, SignedIn, SignInButton, SignInFields, useAccountProjects, useSignInForm, WIDE } from './ConvergeAccount';

export function ConvergeSendDialog() {
  const close = () => useUi.setState({ dialog: null });
  const [error, setError] = useState<string | null>(null);
  const form = useSignInForm(setError);
  const { account, checking, projects, project, setProject, addProject } = useAccountProjects(setError);
  const path = useSession((s) => s.doc?.path ?? null);
  const [name, setName] = useState(() => `${projectTitle(path)}.ifc`);
  const [files, setFiles] = useState<ConvergeFile[]>([]);
  /** Send as a new file of the project, or as a new version of the file chosen below. */
  const [mode, setMode] = useState<'new' | 'version'>('new');
  const [file, setFile] = useState('');
  const [schema, setSchema] = useState('IFC4');
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState<ConvergeSent | null>(null);
  /** The workspaces where the account may make a project; the New project form while it is open. */
  const [creatable, setCreatable] = useState<ConvergeWorkspace[]>([]);
  const [draft, setDraft] = useState<{ code: string; name: string; workspace: string } | null>(null);
  /** The project's plans and sections, those chosen to go with the model, and what became of them. */
  const [views, setViews] = useState<DrawingView[]>([]);
  const [picked, setPicked] = useState<string[]>(() => chosenDrawings(path));
  const [drawn, setDrawn] = useState<DrawingSent[] | null>(null);
  /** The project's own file (.lapin) goes with the model, so Get can open the original: on until turned off. */
  const [withNative, setWithNative] = useState(nativeChosen);
  const [native, setNative] = useState<NativeSent | null>(null);
  const [nativeError, setNativeError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    listDrawings().then((list) => { if (live) setViews(list); }).catch(() => undefined);
    return () => { live = false; };
  }, [path]);
  const pick = (id: string, on: boolean) => {
    const next = on ? [...picked.filter((x) => x !== id), id] : picked.filter((x) => x !== id);
    setPicked(next); keepDrawings(path, next); setDrawn(null);
  };
  const sending = views.filter((v) => picked.includes(v.id)).map((v) => v.id);

  useEffect(() => {
    setCreatable([]); setDraft(null);
    if (!account) return;
    let live = true;
    // Only to offer New project: a server that cannot say is one where the button is not shown.
    listWorkspaces().then((list) => { if (live) setCreatable(list.filter((w) => w.canCreate)); }).catch(() => undefined);
    return () => { live = false; };
  }, [account]);

  const openDraft = () => {
    const title = projectTitle(path);
    setDraft({ code: codeOf(title), name: title, workspace: (creatable.find((w) => w.isDefault) ?? creatable[0])?.id ?? '' });
    setSent(null); setError(null);
  };
  const doCreate = async () => {
    if (!draft) return;
    setBusy(true); setError(null);
    try { addProject(await createProject(draft.code.trim(), draft.name.trim(), draft.workspace)); setDraft(null); }
    catch (e) { setError(message(e)); } finally { setBusy(false); }
  };

  // A project chosen: its IFC files, the last one sent to (or the one with this name) chosen.
  useEffect(() => {
    setFiles([]); setFile(''); setMode('new');
    if (!account || !project) return;
    let live = true;
    listFiles(project).then((list) => {
      if (!live) return;
      const mine = sendable(list);
      setFiles(mine);
      const target = sendTarget(mine, useConverge.getState().file, `${projectTitle(path)}.ifc`);
      setMode(target === NEW_FILE ? 'new' : 'version');
      setFile(target === NEW_FILE ? mine[0]?.id ?? '' : target);
    }).catch((e) => setError(message(e)));
    return () => { live = false; };
  }, [account, project, path]);

  const chosen = projects.find((p) => p.id === project);
  const locked = mode === 'version' && issued(files.find((f) => f.id === file));
  const canSend = !!account && !!chosen?.canUpload && !locked && (mode === 'new' ? name.trim().length > 0 : !!file);
  const choose = (m: 'new' | 'version') => { setMode(m); setSent(null); };
  const preview = useModelPreview(account && !draft && mode === 'version' ? file : '');

  const doSend = async () => {
    setBusy(true); setError(null); setSent(null); setDrawn(null); setNative(null); setNativeError(null);
    try {
      const r = await sendToServer({ projectId: project, fileId: mode === 'new' ? NEW_FILE : file, name, schema });
      // The file chosen at once, listed as the send told it, so the next send adds a version to it whatever happens to the
      // drawings or to the server's list, asked for afterwards.
      setFiles((list) => withSent(list, r)); setMode('version'); setFile(r.id); setSent(r);
      // The project's own file next to it: a failure of it does not undo the IFC, it is said beside it.
      if (withNative) {
        try { setNative(await sendNativeToServer(project, r)); } catch (e) { setNativeError(message(e)); }
      }
      // The drawings go with the model, placed in the file just sent (also when the model itself had not changed).
      if (sending.length) setDrawn(await sendDrawings(project, r, sending));
      setFiles(sendable(await listFiles(project)));
    } catch (e) { setError(message(e)); } finally { setBusy(false); }
  };

  return (
    <div className="dialog-backdrop" onMouseDown={backdropClose(close)}>
      <div className="dialog" role="dialog" aria-label="Send to Converge IFC" data-testid="converge-send" onClick={(e) => e.stopPropagation()}>
        <header className="dialog-head"><span className="panel-title">Send to Converge IFC</span><button type="button" className="icon" onClick={close} title="Close"><X size={15} /></button></header>
        <div className="dialog-body">
          {checking ? <p className="muted">Looking for your account…</p> : !account ? <SignInFields form={form} setError={setError} /> : (
            <>
              <SignedIn account={account} setError={setError} />
              <dl className="fields">
                <dt>Project</dt>
                <dd style={{ display: 'flex', gap: 6 }}>
                  <select className="converge-project" style={{ flex: 1 }} value={project} disabled={busy || !!draft} onChange={(e) => { setProject(e.target.value); setSent(null); }}>
                    {projects.length === 0 && <option value="">no project on this server</option>}
                    {projects.map((p) => <option key={p.id} value={p.id} data-no-i18n>{p.code} · {p.name}</option>)}
                  </select>
                  {creatable.length > 0 && !draft && <button type="button" className="btn" data-action="converge-new-project" disabled={busy} onClick={openDraft}>New project</button>}
                </dd>
                {draft && <>
                  <dt>Code</dt>
                  <dd><input className="converge-project-code" maxLength={8} value={draft.code} placeholder="2–8 letters or digits" onChange={(e) => setDraft({ ...draft, code: e.target.value.toUpperCase() })} /></dd>
                  <dt>Name</dt>
                  <dd><input className="converge-project-name" style={WIDE} maxLength={200} value={draft.name} onChange={(e) => setDraft({ ...draft, name: e.target.value })} /></dd>
                  {creatable.length > 1 && <>
                    <dt>Workspace</dt>
                    <dd><select className="converge-workspace" value={draft.workspace} onChange={(e) => setDraft({ ...draft, workspace: e.target.value })}>
                      {creatable.map((w) => <option key={w.id} value={w.id} data-no-i18n>{w.name}</option>)}
                    </select></dd>
                  </>}
                  <dt />
                  <dd style={{ display: 'flex', gap: 6 }}>
                    <button type="button" className="btn primary" data-action="converge-create-project" disabled={busy || !isProjectCode(draft.code) || !draft.name.trim()} onClick={() => void doCreate()}>Create</button>
                    <button type="button" className="btn" disabled={busy} onClick={() => setDraft(null)}>Cancel</button>
                  </dd>
                </>}
                {!draft && <>
                <dt>Send as</dt>
                <dd><span className="seg small" role="radiogroup" aria-label="Send as">
                  <button type="button" role="radio" aria-checked={mode === 'new'} className={`seg-item${mode === 'new' ? ' on' : ''}`} data-action="converge-send-new" disabled={busy} onClick={() => choose('new')}>New file</button>
                  <button type="button" role="radio" aria-checked={mode === 'version'} className={`seg-item${mode === 'version' ? ' on' : ''}`} data-action="converge-send-version" disabled={busy || files.length === 0} onClick={() => choose('version')}>New version</button>
                </span></dd>
                {mode === 'new' ? <>
                  <dt>Name</dt>
                  <dd><input className="converge-name" style={WIDE} value={name} onChange={(e) => { setName(e.target.value); setSent(null); }} /></dd>
                </> : <>
                  <dt>File</dt>
                  <dd><select className="converge-file" value={file} onChange={(e) => { setFile(e.target.value); setSent(null); }}>
                    {files.map((f) => <option key={f.id} value={f.id} data-no-i18n>{f.fileName} · {f.revisionCode} · {f.status}</option>)}
                  </select></dd>
                </>}
                <dt>Schema</dt>
                <dd><select className="converge-schema" value={schema} onChange={(e) => setSchema(e.target.value)}>
                  <option value="IFC4">IFC4: read everywhere</option>
                  <option value="IFC4X3">IFC4X3: terrain and infrastructure as IFC 4.3 names them</option>
                </select></dd>
                </>}
              </dl>
              {!draft && views.length > 0 && (
                <div className="converge-drawings" style={{ margin: '8px 0' }}>
                  <div className="panel-title">Drawings</div>
                  <p className="muted small">Plans and sections go with the model as DXF and are placed in it on the server.</p>
                  <div style={{ maxHeight: 150, overflowY: 'auto' }}>
                    {views.map((v) => (
                      <label key={v.id} style={{ display: 'flex', gap: 6, alignItems: 'baseline' }} title={v.problem ?? undefined}>
                        <input type="checkbox" className="converge-drawing" data-view={v.id} checked={picked.includes(v.id)} disabled={busy} onChange={(e) => pick(v.id, e.target.checked)} />
                        <span data-no-i18n>{v.name}{v.storey ? ` · ${v.storey}` : ''}</span>
                        <span className="muted small">{v.kind === 'plan' ? 'Floor plan' : 'Section'}</span>
                      </label>
                    ))}
                  </div>
                </div>
              )}
              {!draft && (
                <label style={{ display: 'flex', gap: 6, alignItems: 'baseline', margin: '8px 0' }}>
                  <input type="checkbox" className="converge-native" checked={withNative} disabled={busy} onChange={(e) => { setWithNative(e.target.checked); keepNativeChoice(e.target.checked); }} />
                  <span>Also send the Lapin file</span>
                </label>
              )}
              {preview && <TurntablePreview src={preview} />}
              {locked && <p className="error small" data-testid="converge-issued">{ISSUED}</p>}
              {chosen && !chosen.canUpload && <p className="error small">Your roles in this project do not allow sending files.</p>}
              <p className="muted small">The whole project goes as one IFC file. On the server it is work in progress until it is shared or published there.</p>
              {drawn && drawn.length > 0 && (
                <ul className="small" data-testid="converge-drawings-sent" style={{ margin: '4px 0', paddingLeft: 18 }}>
                  {drawn.map((d) => (
                    <li key={d.view} className={d.error ? 'error' : undefined}>
                      <span data-no-i18n>{d.fileName ?? d.name ?? d.view}{d.revisionCode ? ` · ${d.revisionCode}` : ''}: </span>
                      {d.error ? <span data-no-i18n>{d.error}</span> : d.placed ? <span>placed in the model</span> : <><span>sent, not placed</span>{d.note && <span data-no-i18n> ({d.note})</span>}</>}
                    </li>
                  ))}
                </ul>
              )}
              {withNative && !draft && <p className="muted small">The Lapin file is the whole project, with its history: everyone who can read this server project can download it.</p>}
              {native && <p className="small" data-testid="converge-native-sent" data-no-i18n>{native.unchanged ? `${native.fileName}: already like this on the server, at ${native.revisionCode}.` : `${native.fileName}: now at ${native.revisionCode}.`}</p>}
              {nativeError && <p className="error small" data-testid="converge-native-error" data-no-i18n>{nativeError}</p>}
              {sent && <p data-testid="converge-sent">{sent.unchanged ? `Nothing sent: ${sent.fileName} is already like this on the server, at ${sent.revisionCode}.` : `Sent: ${sent.fileName}, now at ${sent.revisionCode}.`}</p>}
            </>
          )}
          {error && <p className="error small" data-testid="converge-error" data-no-i18n>{error}</p>}
        </div>
        <footer className="dialog-foot">
          <span className="grow" />
          <button type="button" onClick={close}>{sent ? 'Close' : 'Cancel'}</button>
          {!checking && !account && <SignInButton form={form} />}
          {account && <button type="button" className="btn primary" data-action="converge-send" disabled={busy || !canSend || !!draft} onClick={() => void doSend()}>{busy ? 'Sending…' : 'Send'}</button>}
        </footer>
      </div>
    </div>
  );
}
