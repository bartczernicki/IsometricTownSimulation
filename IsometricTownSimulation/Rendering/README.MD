# Rendering

`IsometricTownSimulation.Rendering`

[GroundMark](GroundMark.cs) describes a temporary mark on the pavement. Its ID lets the renderer track the same mark across snapshots. Its X and Z coordinates locate it, and its opacity controls how it fades.

## Related code

- [NightWalks](../Activities/NightWalks.cs) — Creates the marks and calculates their remaining opacity.
- [ground-marks.js](../../wwwroot/js/ground-marks.js) — Draws the marks in the browser.
