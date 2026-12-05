/**
 * File → Collaborate → Converge IFC: BCF topics…: the project's remarks (BCF topics) and a Converge IFC project's issues brought
 * together. Sync sends the remarks first (new ones made on the server, changes made here after the server's last change, comments
 * and viewpoints the server lacks), then reads the server's issues back into the remarks; Get only does the second half.
 * Nothing is deleted on either side.
 */

import { useEffect, useState } from 'react';
import { notify, useUi } from '@lapin/sdk';
import { X } from 'lucide-react';
import { backdropClose } from './backdrop';
import { countRemarks, syncIssues, type IssuesGot, type IssuesSent } from './convergeifc';
import { message, SignedIn, SignInButton, SignInFields, useAccountProjects, useSignInForm } from './ConvergeAccount';

export function ConvergeIssuesDialog() {
  const close = () => useUi.setState({ dialog: null });
  const [error, setError] = useState<string | null>(null);
  const form = useSignInForm(setError);
  const { account, checking, projects, project, setProject } = useAccountProjects(setError);
  const [remarks, setRemarks] = useState<{ all: number; open: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState<{ sent: IssuesSent | null; got: IssuesGot } | null>(null);

  useEffect(() => { void countRemarks().then(setRemarks); }, [done]);
  useEffect(() => setDone(null), [project]);

  const chosen = projects.find((p) => p.id === project);
  const canSend = !!chosen?.canUpload;

  const run = async (send: boolean) => {
    setBusy(true); setError(null); setDone(null);
    try {
      const r = await syncIssues(project, send);
      setDone(r);
      notify(send ? 'BCF topics synced with Converge IFC.' : 'BCF topics got from Converge IFC.');
    } catch (e) { setError(message(e)); } finally { setBusy(false); }
  };

  return (
    <div className="dialog-backdrop" onMouseDown={backdropClose(close)}>
      <div className="dialog" role="dialog" aria-label="BCF topics on Converge IFC" data-testid="converge-issues" onClick={(e) => e.stopPropagation()}>
        <header className="dialog-head"><span className="panel-title">BCF topics on Converge IFC</span><button type="button" className="icon" onClick={close} title="Close"><X size={15} /></button></header>
        <div className="dialog-body">
          {checking ? <p className="muted">Looking for your account…</p> : !account ? <SignInFields form={form} setError={setError} /> : (
            <>
              <SignedIn account={account} setError={setError} />
              <dl className="fields">
                <dt>Project</dt>
                <dd><select className="converge-project" value={project} onChange={(e) => setProject(e.target.value)}>
                  {projects.length === 0 && <option value="">no project on this server</option>}
                  {projects.map((p) => <option key={p.id} value={p.id} data-no-i18n>{p.code} · {p.name}</option>)}
                </select></dd>
                <dt>Topics here</dt>
                <dd data-no-i18n>{remarks ? `${remarks.all} · ${remarks.open} ●` : '…'}</dd>
              </dl>
              <p className="muted small">Sync sends this project's BCF topics (Manage → Model remarks) to the project on the server, then brings the server's topics here. A change wins over the other side's when it was made later. Nothing is deleted on either side.</p>
              {!canSend && chosen && <p className="muted small">Your role in this project does not let you send topics: Get only brings the server's topics here.</p>}
              {done && (
                <ul className="converge-issues-result small" data-testid="converge-issues-result">
                  {done.sent && <li>Sent: <span data-no-i18n>{done.sent.created} + {done.sent.updated} ↑ · {done.sent.comments} 💬 · {done.sent.viewpoints} 📷</span></li>}
                  {done.sent && done.sent.newerOnServer > 0 && <li><span data-no-i18n>{done.sent.newerOnServer}</span> changed later on the server: theirs kept.</li>}
                  <li>Got: <span data-no-i18n>{done.got.topics} ({done.got.added} + {done.got.updated} ↓)</span></li>
                  {done.sent?.refused.map((r, i) => <li key={i} className="error" data-no-i18n>{r.title}: {r.reason}</li>)}
                </ul>
              )}
            </>
          )}
          {error && <p className="error small" data-testid="converge-error" data-no-i18n>{error}</p>}
        </div>
        <footer className="dialog-foot">
          <span className="grow" />
          <button type="button" onClick={close}>Close</button>
          {!checking && !account && <SignInButton form={form} />}
          {account && <button type="button" data-action="converge-issues-get" disabled={busy || !project} onClick={() => void run(false)}>Get only</button>}
          {account && <button type="button" className="btn primary" data-action="converge-issues-sync" disabled={busy || !project || !canSend} onClick={() => void run(true)}>{busy ? 'Syncing…' : 'Sync'}</button>}
        </footer>
      </div>
    </div>
  );
}
