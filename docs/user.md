# Converge IFC

## Installing

It is an extension for Lapin's desktop app, 0.1.2485 or newer: **File → Extensions…**, find **Converge IFC**, **Install**, then restart Lapin.

## What it is

**Converge IFC** is a server for IFC deliverables, a common data environment after ISO 19650: files with versions and revision codes that go from work in progress to shared and published, with issues (BCF). **File → Collaborate → Converge IFC: Send…** and **Converge IFC: Get…** exchange IFC files with it from Lapin.

They are in the desktop app, not in Lapin for the browser. Use them when your team's deliverables live on such a server; to keep the Lapin project itself on a server, with its history, use **Save to server…** instead. In a shared session only the host can use them: the account is the host's.

You need an account on a Converge IFC server (next.converge.ing, or your firm's own) and a role in the project: any member can get files; to send, you need the author, reviewer or approver role.

## Signing in

The first time, either dialog asks for your account:

- **Server**: the Converge IFC server, `https://next.converge.ing` (the **Use the Converge IFC server** button fills it in), or your firm's own server's address, for example `https://cde.example.com`. It must be `https` (`http` only for a server on this computer).
- **Token**: a personal API token you make on the server, in the account menu under **API tokens**. **Make a token** opens that page in your browser.
- **Remember**: the token is kept in your computer's secure store (Keychain, Credential Manager or Secret Service). It is never written into the project, Lapin's settings or a report.

No account yet? **Sign up** opens the server's sign-up page in your browser. Both links go to the server in the Server field, or to the Converge IFC server while the field is empty.

**Sign in** checks the token with the server. Later the dialogs show your name and the server; **Sign out** forgets the account and its token on this computer.

## Sending

1. Choose **File → Collaborate → Converge IFC: Send…**.
2. Choose the **Project**, or make one with **New project**: a **Code** of 2 to 8 letters or digits (proposed from the Lapin project's name), a **Name** and, when you may make projects in more than one, the **Workspace**; then **Create**. The button is there only when your account may make projects: a server administrator, or the administrator of a workspace. You become the new project's information manager and an author, so you can send to it at once.
3. Under **Send as**, choose **New file** and give its **Name**, or **New version** and choose the **File**: one of the project's `.ifc` files. Lapin starts on the file you sent to last (or one with the project's name); otherwise on **New file**. For **New version** the dialog shows the file's picture, as **Get…** does. A file takes a new version only while it is **work in progress**: for a shared, published or archived one, start a new revision of it on the server first.
4. Choose the **Schema**: IFC4, read everywhere, or IFC4X3, for terrain and infrastructure.
5. **Send** writes the whole project as one IFC file and uploads it; **Cancel** stops it.

The dialog then says the file's revision on the server, for example `P01.2`. The new version is work in progress there: sharing, review and publishing happen on the server.

Every export carries the time it was made, so sending again always makes a new version, also when nothing changed in the model.

## Drawings with the model

Under **Drawings**, Send lists the project's floor plans and sections. Each one you tick goes with the model as a DXF, with its dimensions, tags and text, named after the model and the view (`House_Ground-floor.dxf`). A drawing sent before gets a new version of the same file. On the server, each drawing becomes a drawing of the model you just sent and is placed in it:

- a floor plan lies at its storey's height, turned as the plan is turned in Lapin;
- a section stands on its cut line, so Converge can show the cut in the model.

A stepped section, or one that is not upright, is sent but not placed. The list after the send says which drawings were placed. A server that cannot place sections yet takes them as plain drawings.

## The Lapin file

**Also send the Lapin file** (on by default, remembered) sends the project's own file next to the IFC, right after it, as `House.lapin` beside `House.ifc`: a new version of the same file each time. An IFC cannot carry everything of a Lapin project; the Lapin file does, so getting the model back loses nothing. It is the whole project with its history: everyone who can read the server project can download it. Turn the box off for a project whose history should stay with you. If the Lapin file cannot be sent (a file that was issued on the server, say), the IFC is sent all the same and the dialog says why.

The two are paired by the server's own upload times: the Lapin file belongs to the IFC version it was sent with. An IFC version that came from another program later has no Lapin file, and is imported.

## Getting

1. Choose **File → Collaborate → Converge IFC: Get…**.
2. Choose the **Project**, the **File** (`.ifc` or `.ifczip`) and the **Version** (the current one by default, marked ●). The dialog shows the model's picture when the server has one (move the mouse across it to turn the model): it is taken when someone opens the model in the server's 3D viewer, and shows the newest version that has a picture.
3. **Get…**: Lapin downloads it to its own folder for that file (`%LOCALAPPDATA%\lapin-converge\files`, one folder per server file, the same for every version), checks it against the server's checksum and opens the **Import IFC** dialog, where you choose what comes in and how: recognised as Lapin elements, as references, or **linked**.

When the server holds the Lapin file that goes with the version you chose, **Original Lapin file: nothing lost** is offered, and chosen by default; **The IFC, imported** takes the IFC as before. The original is downloaded and checked, then saved in the same folder, and the dialog stays open with its path and buttons to use it: **Open in this window** (Lapin with SDK 1.4 or newer: it opens like File → Open and asks first when the open project has unsaved changes), **Open in a new Lapin window** (the project open here is left as it is) and **Show in folder**.

A zipped file is saved unpacked. A download that is damaged, or larger than the server said the file is, is refused: nothing of it is kept, and a file already at that place stays as it was.

## BCF topics

**File → Collaborate → Converge IFC: BCF topics…** brings the project's BCF topics together with the topics of a project on the server. In Lapin they are under **Manage → Model remarks**. Choose the project, then:

- **Sync** sends this project's topics to the server, then brings the server's topics here. A new topic on either side becomes a new topic on the other. Each topic, comment and viewpoint keeps the same GUID on both sides, so the next sync finds it again.
- **Get only** brings the server's topics here without sending anything. Use it when your role in the project only lets you read the topics.

When a topic was changed on both sides, the later change wins. Comments and viewpoints are added on both sides, with the elements they select and their snapshots. A comment you edited here replaces the server's text when your edit is the later one. Nothing is deleted on either side: delete a topic on both sides yourself. Bringing the topics here is one step to undo.

**Topic status.** BCF leaves the statuses, topic types and priorities to each project. Converge IFC proposes buildingSMART's statuses: Open, In Progress, Closed and ReOpened. A value that differs only in capitals is written the way the other side writes it: Lapin's "In progress" arrives as "In Progress", and comes back as "In progress". Lapin's "Resolved" is not one of buildingSMART's statuses: it is sent as it is, and Converge IFC shows it after the others.

## Keeping a linked model up to date

To follow a consultant's model, bring it in **linked**. Later, **Get…** the newer version: it goes to the same place as before. Lapin sees that the project links that file and asks before it fetches anything: *The project links this file as „Hall”. Replace it with the version you are getting and read the link again?*

- **OK**: the file is replaced and the link read again, in one step. **Undo** brings back the model as it was; the file on your computer stays the new one. To get the old one back, **Get…** its version again.
- **Cancel**: nothing is downloaded or changed.

## When something does not work

| What Lapin says | What to do |
|---|---|
| *the server did not accept the token* | check it, or make a new one on the server |
| *the server could not be reached* | check the address and your connection |
| *it is not there* | check the address, and that you are a member of the project |
| *the account may not do that here*, or your roles do not allow sending | ask the project's administrator for the author role |
| *the file is larger than the server takes* | ask the server's administrator about its size limit |
| *the file arrived damaged*, or *the server sent more than the file's size* | try again; if it happens again, tell the server's administrator |
| *Use https* | give the address with `https://` |
| *Signed in, but the token could not be kept on this computer* | you are signed in until Lapin closes; sign in again next time |
