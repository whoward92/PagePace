# Deploying lastpageby.com

One Node container (`lastpageby_web`) behind the Caddy already on the VPS, the same pattern as MedTracker.
Nothing here has been deployed yet.

## Before the first deploy

1. Buy `lastpageby.com` (optionally `.app` and `.co.uk`) and point A records at the VPS.
2. Replace the placeholders in `website/site/*.html`: `[CONTACT EMAIL]`, `[TRADER NAME]`, `[TRADING ADDRESS]`, `[PHONE]`.
3. Stripe: a one-time GBP 3.99 price, the Terms URL `https://lastpageby.com/terms` in Checkout settings, and a webhook to
   `https://lastpageby.com/api/webhook` for `checkout.session.completed` and `checkout.session.async_payment_succeeded`.
   If the account is shared with another product, check that product's webhook ignores sessions that are not its own.
4. Resend: add `lastpageby.com` as a sending domain and publish its DNS records.

## Build the downloads

```powershell
dotnet publish src/LastPageBy.App -f net10.0-android -c Release
dotnet publish src/LastPageBy.App -f net10.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained -p:UseMonoRuntime=false -p:WindowsAppSDKSelfContained=true -o releases/windows
Compress-Archive releases/windows/* releases/LastPageBy-1.0.0-windows.zip
```

Test both files on a real phone and a PC without the .NET SDK before uploading. Copy them to
`/srv/lastpageby/downloads/`, named as in `.env`.

## Deploy

On the VPS:

| From | To |
|---|---|
| `website/site/*` | `/srv/lastpageby/site/` |
| `server.js`, `package.json`, `package-lock.json`, `Dockerfile`, `.dockerignore` | `/docker/lastpageby/api/` |
| `docker-compose.yml` | `/docker/lastpageby/` |
| `.env.sample`, filled in | `/docker/lastpageby/.env` (mode 600) |

Then `cd /docker/lastpageby && docker compose up -d --build`, append `Caddyfile.snippet` to the Caddyfile (drop the
`.app` and `.co.uk` names if not bought), validate and reload Caddy. `MedTrackerCheckout/DEPLOY.md` in the MedTracker
repository has the safe reload script.

## Check before going live

With Stripe test keys, buy once: both download buttons appear, the email arrives, both files download and install.
Then swap to live keys, change `DOWNLOAD_HMAC_SECRET`, restart, make one real purchase and refund it.
