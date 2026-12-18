# Last Page By

Reading tracker for Android and Windows. .NET 10 MAUI and SQLite, with all data kept on the device.

## Workflow

- Never commit to `main`. Each change gets its own branch and a pull request into `main`.
- GitHub runs the tests and an Android build on each pull request (`.github/workflows/ci.yml`). Both must pass before merging.
- The owner merges. Delete the branch, locally and on GitHub, only after its PR is merged.

## Layout

- `website/site`: static marketing pages for lastpageby.com. `website/checkout`: Node service for Stripe and downloads; see its
  `DEPLOY.md`.
- `src/LastPageBy.Core`: all logic and storage, with no MAUI reference. New rules go here, with tests.
- `src/LastPageBy.App`: MAUI screens, view models and device services.
- `tests/LastPageBy.Tests`: xUnit. `TestApp` gives each test a real temporary database and a clock it controls.

## Commands

```powershell
dotnet test tests/LastPageBy.Tests
dotnet build src/LastPageBy.App -f net10.0-windows10.0.19041.0
dotnet publish src/LastPageBy.App -f net10.0-android -c Release
```

Check Android changes in a Release build. Trimming can break things that work in Debug.

## Rules that are easy to break

- Pages read are worked out from session end positions, never stored, so edits and backdating stay correct.
- Days are reading days, which end at 3am by default. Use `ReadingDay.Of`, not the calendar date.
- Starting and imported pages count in all-time totals, but never in daily charts, streaks or pace.
- Change the schema by adding a step to `Data/Migrations.cs`. Never edit a released step. Test the upgrade from the version before.
- Keep `AllowedDelay` set on reminders. The library's default silently drops any more than a minute late.
- Open Library requests send the app name and version only, never an email address, at most one a second.
- Stay on .NET 10, which `global.json` pins, and on package versions that support it. Barcode scanning and reminder packages are Android only.

## Configuration

`TechnicalSpecifications/Configuration.md` lists settings, permissions and data locations. It is git-ignored, so it may
be missing from a fresh clone. Update it when configuration changes, and never commit it.
