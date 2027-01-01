# Tasks

## 1. Page for one crew

- [x] 1.1 Test-first: the side menu lists crews only when there are two or more, choosing one shows it, and a crew that is gone is replaced by another one or the page without a crew; verify the new tests in `AppTests` pass
- [x] 1.2 Test-first: member rows with face, admin mark, hosting, offline host, last played, no connection and no name; verify a table-driven test covers each scenario of the spec
- [x] 1.3 Build the page and the side menu after `docs/mockups/desktop/crew.html`, with English and German texts; verify the screenshot `crew` matches the mockup
- [x] 1.4 Verify the group with `dotnet test tests/Crewtorch.Desktop.Tests`

## 2. Dialogs and menus

- [x] 2.1 Test-first: a question can hold a form, gives its first input the focus, keeps the keyboard inside and shows errors in the form; verify the tests pass
- [x] 2.2 Test-first: invite dialog with link and copy button; verify the link reaches the clipboard and works once
- [x] 2.3 Test-first: dialog to join or create another crew, which then shows the new crew, and keeps a link that does not work; verify the tests pass
- [x] 2.4 Test-first: menus for members and the crew, with the reason for the only admin; verify admins and members are offered the right actions and removing still asks first
- [x] 2.5 Test-first: rename a crew through a new method in `ServerApi`; verify another member sees the new name without a restart
- [x] 2.6 Add the dialogs to the test of all screens in both languages; verify with `dotnet test tests/Crewtorch.Desktop.Tests`

## 3. Storage

- [x] 3.1 Test-first: bar and numbers, the warning from 90 percent, and a number that includes an upload made after connecting; verify the tests pass
- [x] 3.2 Load the number when the page opens and when a save of the crew changes; verify with `dotnet test tests/Crewtorch.Desktop.Tests`

## 4. Other pages

- [x] 4.1 Test-first: the page without a crew only mentions creating one when the server allows it; verify the test passes for both cases
- [x] 4.2 Give the selected save in the sharing page a clear look; verify in the screenshot `share`
- [x] 4.3 Test-first: the row of faces has no space for the torch when nobody hosts; verify the test passes and check the screenshots `en-overview` and `world`
- [x] 4.4 Put the settings into the new order and align the device columns; verify in the screenshot `settings`
- [x] 4.5 Verify the group with `dotnet test tests/Crewtorch.Desktop.Tests`

## 5. After the first look of the owner

- [x] 5.1 Test-first: the copy button says that the link was copied, and selected text has enough contrast in both looks; verify the tests pass
- [x] 5.2 Test-first: the look follows Windows, can be chosen in the settings and survives a restart; verify the tests pass
- [x] 5.3 Name all colors after their use and add the dark ones; verify in dark screenshots of all pages, dialogs and menus
- [x] 5.4 Test-first: replace the form for a SteamID64 by adding a member to another crew from the menu; verify the tests pass
- [x] 5.5 Test-first: a color for each face from the SteamID64, different within a crew; verify the tests pass
- [x] 5.6 Verify the group with `dotnet test tests/Crewtorch.Desktop.Tests`

## 6. Whole app

- [x] 6.1 Verify `dotnet publish src/Crewtorch.Desktop -r win-x64` gives no new trimming or AOT warnings and the app starts
- [x] 6.2 Owner looks at the screenshots of all changed pages in both languages; verify the problems found are fixed
