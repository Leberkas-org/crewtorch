# Tasks

## 1. Continuous builds

- [x] 1.1 Add `ci.yml` with format check, build and all tests on Linux and Windows; verify the workflow file passes `actionlint`
- [x] 1.2 Add the licence list and a check for unknown licences; verify the build fails with a test entry removed from the allowed list
- [ ] 1.3 Owner creates the GitHub repository and pushes; verify the first run is green

## 2. Server setup

- [ ] 2.1 Add `deploy/` with the compose files, Traefik labels and an example settings file; verify it starts on a clean Linux machine and no database port is open
- [ ] 2.2 Write `docs/hosting.md` with setup, settings, update, backup and restore; verify by following it on an empty machine, including the data check after a restore

## 3. Releases

- [ ] 3.1 Add `release.yml` with tests, images for amd64 and arm64, Velopack packages and a draft release; verify the workflow file passes `actionlint`
- [ ] 3.2 Add the About page with version, licence and source link; verify a test checks the link for the built version
- [ ] 3.3 Owner pushes a pre-release tag; verify both images become healthy and the installer works on a clean Windows
- [ ] 3.4 Owner pushes a second pre-release tag; verify the installed app updates itself and the server keeps its data
- [ ] 3.5 Verify that a tag with a failing test publishes nothing

## 4. First public version

- [ ] 4.1 Write a short README with what it does, download and a link to the hosting guide; verify the owner approves it
- [ ] 4.2 Owner deploys the pre-release on the VPS and the crew uses it for a week; verify no save was lost and the open problems are fixed or listed
