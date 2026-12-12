// Stands for @lapin/sdk in the tests (the app gives the real one when it loads the plug-in): a test that needs a
// function to do something mocks it with vi.mock('@lapin/sdk').
const none = () => undefined;
export const beginProgress = none, call = none, deleteSecret = none, endProgress = none, isDesktop = () => false, notify = none,
  openIfcImport = none, pickPath = none, projectTitle = () => 'Project', readSecret = none, t = (s: string) => s, writeSecret = none;
export const useUi = { setState: none };
const sdk: Record<string, unknown> = {};
export default sdk;
export const useSession = none;
