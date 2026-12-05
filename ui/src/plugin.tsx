/**
 * The Converge IFC connector as an extension's interface half: File → Collaborate → Converge IFC: Send…, the project sent
 * as IFC to a Converge IFC server (an ISO 19650 common data environment) as a new file or a new version of one; and
 * Converge IFC: Get…, a version of a file there saved on this computer and handed to the IFC import; and Converge IFC: BCF topics…,
 * the project's remarks synced with the project's issues there (BCF).
 */
import { useUi } from '@lapin/sdk';
import { ConvergeGetDialog } from './ConvergeGetDialog';
import { ConvergeIssuesDialog } from './ConvergeIssuesDialog';
import { ConvergeSendDialog } from './ConvergeSendDialog';

const open = (dialog: string) => () => useUi.setState({ dialog });

export default {
  id: 'convergeifc',
  name: 'Converge IFC',
  summary: 'The project sent as IFC to a Converge IFC server, a common data environment (ISO 19650) for IFC files, as a new file or a new version of one; and versions of the files there fetched into the IFC import.',
  dialogs: { convergeifcSend: ConvergeSendDialog, convergeifcGet: ConvergeGetDialog, convergeifcIssues: ConvergeIssuesDialog },
  fileActions: [
    { id: 'convergeifc.send', label: 'Converge IFC: Send…', menu: 'convergeifc-send', section: 'collaborate' as const, run: open('convergeifcSend') },
    { id: 'convergeifc.get', label: 'Converge IFC: Get…', menu: 'convergeifc-get', section: 'collaborate' as const, run: open('convergeifcGet') },
    { id: 'convergeifc.issues', label: 'Converge IFC: BCF topics…', menu: 'convergeifc-issues', section: 'collaborate' as const, run: open('convergeifcIssues') },
  ],
};
