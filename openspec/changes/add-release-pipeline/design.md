# Design

## Context

Server, client and app exist and are tested locally. The repository is not public yet.

## Goals / Non-Goals

**Goals:**
- A release is one pushed tag and needs no manual build.

**Non-Goals:**
- Code signing, a public server, a website, Linux packages of the app.

## Decisions

- **Two workflows:** `ci.yml` for pull requests and `main`, `release.yml` for tags `v*`. The release runs the full test suite again instead of trusting an earlier run.
- **Runners:** Linux for the server and MongoDB tests, Windows for the app and Velopack.
- **Publishing last:** image and installer are built and tested first. The GitHub Release starts as a draft and becomes public only when everything is uploaded, so apps never see half a release.
- **Actions are pinned to commit hashes**, and each job gets only the rights it needs.
- **Example with labels for Traefik**, joining an existing Traefik network, because many owners already run one. A second file adds Traefik for those who do not.
- **Backups** stop the server, run `mongodump` and start it again. A dump of a running single node can miss data that belongs together.

## Risks / Trade-offs

- [A broken app update reaches everyone] → Every release is first tested as a pre-release by the owner, whose app follows a separate channel.
- [Notices are incomplete] → The list is generated from the packages, and the build fails when a licence is unknown.
- [Pushing is the owner's job] → The tasks mark every step the owner has to do.
