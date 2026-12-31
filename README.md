# Rush Hour

A sliding-car puzzle game for iPhone, built in Unity 6 in October 2026. Slide the cars and trucks out of the way to clear the grid.

## What is in this repository

| Path | What it is |
| --- | --- |
| `Assets/GridlockCity/Scripts/GridlockGame.cs` | The game: board, car movement, levels, hints, effects |
| `Assets/GridlockCity/Scripts/GridlockCanvasUI.cs` | Menus and in-game interface |
| `Assets/GridlockCity/Scripts/AdsManager.cs` | Rewarded and interstitial ads |
| `Assets/GridlockCity/Scripts/PremiumManager.cs` | The "remove ads" purchase |
| `Assets/GridlockCity/Editor/GridlockCampaignBuilder_v3.cs` | Editor tool that builds the level campaign |
| `ProjectSettings/`, `Packages/` | Unity project settings |

## What is left out

- Third-party art, music and sound packs, because they are not mine to republish. The project does not run without them.
- The generated level file and other resources.
- My ad network and store IDs, which are replaced with placeholders.

## Credits

- The level campaign is built from Michael Fogleman's public Rush Hour puzzle database.
- The code was written with AI coding tools. I decided the features and design, tested each build and directed the fixes.
