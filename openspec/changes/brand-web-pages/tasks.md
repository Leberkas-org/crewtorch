# Tasks

## 1. Shared frame

- [x] 1.1 Test-first: `SourceLink` gives the plain address and says whether it is on GitHub, also for an empty address, another host and a host that only ends in the same letters; verify the tests in `tests/Crewtorch.Protocol.Tests` pass
- [x] 1.2 Test-first: `WebPage` returns a whole document with encoded title, logo and tab icon, and a content security policy whose hashes match the styles and the script in it; verify the tests pass
- [x] 1.3 Move the styles and the logo from `docs/mockups/web/index.html` into the frame, with the look following the browser; verify no address of another site is loaded, by a test over the document
- [x] 1.4 Verify the group with `dotnet test tests/Crewtorch.Protocol.Tests`

## 2. Home and invite pages

- [x] 2.1 Test-first: home and invite pages for a source address on GitHub, one elsewhere and none, with the right buttons, icons and links; verify the tests in `tests/Crewtorch.Server.Tests` pass
- [x] 2.2 Test-first: the security headers are sent and the home page is the same before and after a crew exists; verify the tests pass
- [x] 2.3 Build both pages and the picture after the mockup; verify in screenshots at 1280 and 360 pixels, light and dark
- [x] 2.4 Build the copy button, the message for a link without a code and the text for browsers without scripts; verify each case in a real browser, and that no request contains the code
- [x] 2.5 Verify in a real browser that the scenes run in order, a friend can be chosen with mouse and keyboard, pointing pauses, less motion stands still, and the console shows no error
- [x] 2.6 Test-first: read `CREWTORCH_IMPRINT` and `CREWTORCH_PRIVACY` as a text, with both kinds of line breaks, as an address, as a broken address and as nothing; verify the tests in `OperationTests` pass
- [x] 2.7 Test-first: the links to the Impressum and the privacy policy on home and invite, each also without the other, and their pages with an encoded text; verify the tests pass
- [x] 2.8 Add the settings to `deploy/compose.yaml`, `deploy/.env.example` and `docs/hosting.md`; verify with `docker compose config` that a text with several lines from `.env` reaches the server
- [x] 2.9 Verify the group with `dotnet test tests/Crewtorch.Server.Tests`

## 3. End of a sign-in

- [x] 3.1 Test-first: the two sign-in addresses answer errors, including too many attempts, with a page that has the links of the owner and the same status code as before, while `/v1/auth/token` and the other addresses keep `application/problem+json`; verify the tests pass
- [x] 3.2 Test-first: the app answers the browser with the new page when signing in worked and when it was refused; verify the tests in `tests/Crewtorch.Client.Tests` pass
- [x] 3.3 Verify the group with `dotnet test tests/Crewtorch.Server.Tests` and `dotnet test tests/Crewtorch.Client.Tests`

## 4. Whole system

- [x] 4.1 Verify `dotnet format --verify-no-changes` and all test projects pass
- [x] 4.2 Verify `docker build -f src/Crewtorch.Server/Dockerfile .` works and the container serves the home page
- [x] 4.3 Verify `dotnet publish src/Crewtorch.Desktop -r win-x64 -c Release` gives no new trimming or AOT warnings
- [x] 4.4 Test-first: the Impressum with the fixed wording around the details of the owner, and the privacy policy with the scenarios of the spec; verify the tests pass
- [x] 4.5 Test-first: a test that lists the stored fields and points to the policy; verify it fails when a field is added
- [x] 4.6 Write both texts in German and English and compare each statement with the code; verify in screenshots at 1280 and 360 pixels
- [x] 4.7 Update `deploy/.env.example` and `docs/hosting.md`, and verify the group with `dotnet test tests/Crewtorch.Server.Tests`
- [x] 4.8 Test-first: the legal pages in one language, chosen by the browser or the visitor; verify the tests pass
- [x] 4.9 Test-first: all pages in German and English, chosen by the browser or the visitor, also in the app; verify the tests pass, and in a real browser that the invite code survives a change of the language
- [x] 4.10 Owner looks at the finished pages; verify the problems found are fixed
