# Google Play release plan

Decisions settled with the owner:

| Item | Decision |
|---|---|
| Developer account | Organization, using the existing D-U-N-S number. Fresh signup (or reuse) with a payments profile. $25 one-time fee. No closed-test gate |
| Model | Paid app, one payment, base price about 3.99 GBP (must stay under 6.99). A free app can never become paid, but a paid app can become free |
| Platforms | Android only on Play. The website (lastpageby.com) sells the Android APK and the Windows app together |
| Package | `com.willhoward.lastpageby`. Permanent once published |
| Signing | Play App Signing. `pagepace.keystore` is the upload key, backed up offline and in a password manager |
| Audience | 18+, not child-directed. Expected rating: Everyone |
| Countries | All that support paid apps |
| Trader details | Public on the listing: business address, business phone, project email |
| Support | Project email plus the website support page |
| Privacy policy | `docs/privacy.md`, published on the website at `/privacy` |

## Data safety form answers

- Data collected: App activity, in-app search history (title, author or ISBN sent to Open Library).
- Not shared for advertising. Optional. Encrypted in transit (HTTPS). No user account, so nothing to delete.
- Everything else: not collected.
- Privacy policy URL: `https://lastpageby.com/privacy`

## Steps

1. Buy the domain and deploy the website (`website/`). Check the privacy URL loads. Then make the GitHub repository private.
2. Create the Play Console organization account and payments profile. Set the project email and business details.
3. Freeze features. Bump to `1.0.0`, `ApplicationVersion` 5 in `LastPageBy.App.csproj`.
4. Sign and build (see Signing below), then install the APK on a real phone and smoke test: barcode scan, cover photo, reminders after a reboot, Goodreads import,
   backup and restore, upgrade from 0.4.0 data.
5. Create the app in Play Console: name Last Page By, paid, 3.99 GBP, all countries.
6. Fill in: store listing (`docs/store-listing.md`), content rating, target audience 18+, Data safety, ads (none),
   app access (none needed), government/news/health declarations (none).
7. Upload the `.aab` to Internal testing. Install from the Play link. Check it again.
8. Promote to Production. Review takes a few days.
9. Later, separate PR: GitHub Actions release workflow, keystore in secrets.

## Signing

`pagepace.keystore` (alias `pagepace`) is in the repo root and git-ignored. Back it up offline and in a password manager:
losing it means losing the ability to upload updates.

1. Copy `signing.props.example` to `signing.props` (also git-ignored). It holds no secrets.
2. Set the passwords in the shell you build in:

```powershell
$env:PAGEPACE_KEYSTORE_PASSWORD = '...'
$env:PAGEPACE_KEY_PASSWORD = '...'
```

3. `dotnet publish src/LastPageBy.App -f net10.0-android -c Release`. The signed `.aab` and `.apk` are in
   `src/LastPageBy.App/bin/Release/net10.0-android/`. Without `signing.props` the build is debug-signed, as on CI.

An APK signed with the upload key will not install over one signed with the old debug key. Uninstall first, so back up
your data before the smoke test.

## Assets still needed

- Done: 512x512 icon and 1024x500 feature graphic, in `docs/play-assets/`.
- 4 to 8 phone screenshots, taken on the owner's phone with sample books.

## Ongoing

- Play requires a newer target API level each year. Check at each .NET MAUI update.
- Keep the Data safety form and privacy policy in step if network use or permissions change.
