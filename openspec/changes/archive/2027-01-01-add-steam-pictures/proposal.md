# Proposal

## Why

Players recognise their friends by their Steam picture faster than by a letter in a circle. Everybody in a crew has a Steam account, and the SteamID64 is enough to find the public picture.

## What Changes

- The server finds the public Steam picture of each player by SteamID64, without a Steam Web API key and without a new setting.
- It looks when a player signs in and then about once a day, in the background.
- The app shows the picture in the circles on the crew page and on the saves. The host still holds the torch.
- Pictures are only an extra. Whenever there is none, for any reason, the app shows the letter exactly as today.

## Capabilities

### New Capabilities

- `player-pictures`: where the pictures of players come from, who can see them, and what is shown without one.

### Modified Capabilities

None.

## Impact

- `src/Crewtorch.Server`: a background service, a collection for pictures, one route, and one more request to Steam for each player and day.
- `src/Crewtorch.Protocol`: one optional field on a player. Older apps and older servers keep working together with newer ones.
- `src/Crewtorch.Client` and `src/Crewtorch.Desktop`: loading, keeping and showing pictures.
- The server has to be updated before pictures appear. No new dependency.
