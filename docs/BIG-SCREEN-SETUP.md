# Score server, big-screen display and cloud copies: setup

The phone keeps score and saves every game on itself. With this setup, every change is also sent to a
small API on Azure, which keeps the game, winning hands included, in an Azure Cosmos DB database for
**14 days after its last change**. Each saved game gets a **table code** (like `7K9Y-83AB`). With that
code, a computer can show the table full screen (`https://alexpung.github.io/Mahjong-session-keeper/display`)
and guests can follow it on their phones (`…/watch`).

There is no sign-in and nothing personal is stored: no email, no account. Whoever opens the site can
start a game. The phone makes itself a random **keeper key** the first time, and the games it saves
belong to that key. Typing the key into another phone shows the same games there.

```
phone (scores, photos) ──PUT game + keeper key──▶ API on Azure App Service ◀──table code, read only── computer (/display)
                                                   rate limits per address  ◀──table code, read only── guests' phones (/watch)
                                                         │
                                                  Azure Cosmos DB (games, deleted 14 days after their last change)
```

Without this setup the app works on its own: games and photos stay on the phone, with no cloud copy,
display or watching.

You need an Azure subscription and admin rights on this GitHub repository. Allow about 20 minutes.
Steps 1–3 are once only.

**How this relates to MttTracker.** Data goes to Cosmos DB in both, and this app can share the
MttTracker's Cosmos DB account (see step 1). The MttTracker signs people in; this app doesn't, so the
API protects itself with limits instead (see "How the API is protected").

> The commands below are written for **bash**. In Windows PowerShell, use `$VAR = "value"` and a
> backtick `` ` `` for line continuation, or run them in Git Bash or the Azure Cloud Shell.

## 1. Azure resources

With the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli):

```bash
az login
az group create -n mahjong-rg -l westeurope            # any region near you

# Pick an app name that is unique across Azure; it becomes https://<name>.azurewebsites.net
az deployment group create -g mahjong-rg -f infra/main.bicep \
  -p appName=<your-app-name>
```

> **First time on a subscription?** If you see `MissingSubscriptionRegistration`, register the
> providers once (takes a minute) and run the deployment again:
> `az provider register --namespace Microsoft.Web` and `az provider register --namespace Microsoft.DocumentDB`

The output `apiBaseUrl` is the API address. This creates:
- a free **F1** Linux App Service plan;
- a web app running .NET 10, with WebSockets on, HTTPS only, and FTP and basic publishing credentials off;
- a **serverless** Cosmos DB account `<your-app-name>-db` with a database `MahjongSessionKeeper` and a
  container `sessions`. Serverless is billed per request: a game night is a few hundred small writes, so
  expect pennies a month. Account keys are turned off. The container has **Time to Live** on, so each
  game is deleted 14 days after its last change, at no cost;
- read and write access for the web app's managed identity to that database only. The app signs in to
  the database as itself, so there is no database password to keep.

### Or: use the MttTracker's Cosmos DB account

A subscription can have only one free-tier Cosmos DB account. If the MttTracker already has it, add this
app's database to that account instead: its free 1000 RU/s covers the MttTracker's container (400 RU/s)
and this one (400 RU/s). The two apps' data stay in separate databases, and this app's access is
limited to its own database.

```bash
# Find the account and its resource group.
az cosmosdb list --query "[].{name:name, resourceGroup:resourceGroup, freeTier:enableFreeTier}" -o table

az deployment group create -g mahjong-rg -f infra/main.bicep \
  -p appName=<your-app-name> \
     createCosmosAccount=false \
     cosmosAccountName=<mtt-account-name> \
     cosmosResourceGroup=<mtt-resource-group>
```

If that account is serverless, add `cosmosThroughput=0`. To create a new free-tier account rather than a
serverless one, use `cosmosCapacity=FreeTier` (only if the subscription doesn't have one yet).

If the deployment complains about the runtime, `az webapp list-runtimes --os linux` lists the .NET
versions App Service offers in your region.

**About the free plan:** it sleeps after about 20 idle minutes, and the first call afterwards takes
10–30 seconds. The phone shows "Not saved" briefly and retries by itself. It also has a quota of
60 CPU minutes a day, plenty for a game night, and stops the site for the rest of the day (UTC) after about 165 MB
of outgoing data.

**Live updates and B1:** screens and phones keep one WebSocket (SignalR, `/api/live`) open, and the API tells them the
moment something changes. The free plan takes only 5 such connections; every other phone asks every few seconds instead,
so everything works, a little later and with more traffic. **B1** (about $12 a month, or $0.40 a day) takes far more than
a tournament needs and is always on. To change over: in the Azure portal open the App Service plan > **Scale up** > B1,
then in the web app's **Settings** > **Configuration** > **General settings** turn **Always on** on. WebSockets need no
setting: they are always on for Linux apps. Or deploy with `-p sku=B1`, which does both. Deploying again without `sku=B1` moves the plan back to F1.

A 40-player, 6-round tournament with every phone on its page all day sends about 80 MB in some 90,000 requests with live
updates, and about 155 MB in 350,000 without, so don't run one on the free plan.

## 2. Let GitHub deploy to Azure (no passwords)

GitHub Actions signs in to Azure with OpenID Connect: Azure trusts this repository's `main` branch, so
no secret password is stored anywhere.

```bash
APP_ID=$(az ad app create --display-name mahjong-session-keeper-deploy --query appId -o tsv)
az ad sp create --id $APP_ID
az ad app federated-credential create --id $APP_ID --parameters '{
  "name": "github-main",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:alexpung@31250276/Mahjong-session-keeper@1497625873:ref:refs/heads/main",
  "audiences": ["api://AzureADTokenExchange"]
}'
# Allow it to deploy to this one web app only.
az role assignment create --assignee $APP_ID --role "Website Contributor" \
  --scope $(az webapp show -g mahjong-rg -n <your-app-name> --query id -o tsv)

echo "AZURE_CLIENT_ID=$APP_ID"
az account show --query "{AZURE_TENANT_ID:tenantId, AZURE_SUBSCRIPTION_ID:id}"
```

The subject is how GitHub names a run on `main`: the account and the repository, each with its ID
number (`gh api repos/<owner>/<repo> --jq '.owner.id, .id'`), then the branch. For a fork, put in your
own names and IDs. If the deploy stops at the Azure sign-in with *No matching federated identity
record found for presented assertion subject '…'*, the error quotes the subject GitHub sent; set that
one with `az ad app federated-credential update --id $APP_ID --federated-credential-id github-main
--parameters '{…}'`, the same fields as above.

## 3. Repository settings

In GitHub: **Settings → Secrets and variables → Actions**.

| Kind | Name | Value |
|---|---|---|
| Secret | `AZURE_CLIENT_ID` | from step 2 |
| Secret | `AZURE_TENANT_ID` | from step 2 |
| Secret | `AZURE_SUBSCRIPTION_ID` | from step 2 |
| Variable | `AZURE_WEBAPP_NAME` | your app name |
| Variable | `API_BASE_URL` | `https://<your-app-name>.azurewebsites.net` |
| Variable | `TURNSTILE_SITE_KEY` | optional: see [Own domain and Cloudflare](#own-domain-and-cloudflare) |

Then deploy both parts:
1. **Actions → Deploy API to Azure → Run workflow**. It runs the tests, deploys, and checks `/api/health`.
2. **Actions → Build and deploy to GitHub Pages → Run workflow** on `main`, so the site picks up the API address.

After that, both deploy themselves on every push to `main`. The API redeploys only when its code changes.

## Updating from the Google sign-in version

If the API was set up when it still had Google sign-in:

1. **Turn on Time to Live** for the existing container, so old games are deleted: in the portal, the Cosmos
   DB account → **Data Explorer** → `MahjongSessionKeeper` → `sessions` → **Settings** → **Time to Live:
   On (no default)** → **Save**. (Running the deployment in step 1 again does the same.) Until then the API
   logs a warning at start-up, and still hides games older than 14 days.
2. **The old games** were saved with the scorekeeper's Google name and email. The new API can't open
   them (they have no keeper key) and they have no expiry date, so they stay until deleted. To remove
   them, select them in Data Explorer and delete them, or delete the `sessions` container and run the
   deployment again to recreate it empty.
3. **Remove the old settings:** the web app → **Settings → Environment variables**: delete
   `Auth__GoogleClientId`, `Auth__AllowedEmails` and `Auth__TokenLifetimeDays` if present. In GitHub,
   delete the `GOOGLE_CLIENT_ID` variable. The sign-in keys in `/home/data/keys` aren't used any more.
4. The **Google OAuth client** (Google Cloud console → APIs & Services → Credentials) isn't needed; you
   can delete it, or the whole Google Cloud project.

## Using it

- **Phone (scorekeeper):** open the site and start a game; nothing to sign in to. Under the title the
  scoreboard shows "Saved · live on the display" and the table code, with the addresses to type it into.
  - **Your key** on the home page shows this phone's keeper key. **Copy** it somewhere safe (a note, a
    password manager): it is the only way to reach the games from another phone, or after the phone's
    browser data is cleared. **Use a key from another phone** switches this phone to that key.
  - **Past games** lists the games on this phone and those saved under the key in the last 14 days.
    Unfinished ones can be carried on; the single table page (`/table`) also offers the latest unfinished ones.
  - **Change the code** makes a new one; the old code stops working at once (on the display and on guests' phones).
  - **Turning the big screen:** under the code, a small map shows which name is on each side of the big
    screen. **↺ / ↻** turn it until each name faces its player; the display follows at once.
  - Opening the display or guest page on the phone shows the guest layout (the big-screen layout doesn't fit
    a phone; add `?view=big` to see it anyway), with **‹ Back to scorekeeping** at the top.
  - **At the end of a game** (or from Past games) the phone offers:
    - **Hand photos:** the photo taken of each winning hand, kept on the phone only. **Share** opens the
      phone's share menu (WhatsApp, Save Image, Files…) with one winner's photos, or all of them; each photo
      carries a caption band with the hand, the winner and the score, and is named after them. **Download ZIP**
      saves one file with a folder per winner. Photos are deleted from the phone after 60 days.
    - **Cloud copy:** where the game is kept. **Don't keep it in the cloud** deletes it from the server
      now (and its table code stops working); it stays on the phone.
  - On an **iPhone**, Safari (and Chrome, which uses Safari's engine) may clear a site's saved data
    after 7 days without a visit. Adding the site to the Home Screen (Share → Add to Home Screen) and
    opening it from there avoids that.
- **Computer:** open `/display` (on the home page: *on a TV or monitor*), enter the table code (or open `/display/<code>` directly), and press **Full screen**. A big screen that opens the guest page `/watch` is sent to the display too; add `?view=phone` to keep the phone layout.
  - The top-left corner shows the time, or in a timed session the time left.
  - The centre shows the hand in play (東一局 / East 1) and the last result.
  - **Table info** opens a menu with the code, the session, the standings, the hands so far and who has won and dealt in.
  - **English / 中文 / 中文 + English** sets the display's language. It is kept on that computer.
  - **Rotate seats** turns the layout until each name faces the right player. The scorekeeper can do the same from the phone; the display then follows the phone. **Another table** switches to a different code.
  - When a hand is won, a win screen takes over for 20 seconds. It shows the winner and who dealt in, the winning hand (left out when the scorekeeper picked the patterns instead of entering the tiles), each pattern and the score. Tap or press any key to close it sooner. Guests watching on a phone don't get it by itself: they tap the last hand on their page to open it, and tap again to close it. To see it without a game, open `/display?demo=win` (or `?demo=selfdrawn`).
  - The screen is kept awake while the page is open.
- **Guests:** open `/watch` on a phone (the home page links to it) and enter the code. They see the
  scores, the last hand, the standings, every hand so far and the clock, updated as things happen.
  **Patterns** lists the Zung Jung patterns with an example hand for each.
- Only the key that first saved a game can change it. The display and guests can only look.

## How the API is protected

Anyone can save games, so the API limits what one person, or everyone together, can do. Its cost
stays within the free plan's CPU quota and a few cents of Cosmos DB however it is used.

- **The keeper key** is 24 characters from 31 letters and digits (about 119 bits), made on the phone
  with a secure random generator, so it can't be guessed. The server keeps only its SHA-256 hash.
- **Per address:** 120 requests a minute to the keeper calls, and at most 10 new games and 10 new tournaments an hour (IPv6 addresses
  count by /56, since one customer often has many /64 blocks).
- **Per game:** at most 30 saves a minute (a game makes one per hand). A saved game is at most 256 KB.
- **For everyone together:** at most 120 new games and 60 new tournaments an hour, 600 saves a minute and 1,200 other keeper calls
  a minute. Past that the API answers "busy" for a minute rather than running up costs. These are far above
  what a few tables use.
- **New games need a person** when Cloudflare Turnstile is set up (`Turnstile__SecretKey`): the app gets a
  token, usually without anyone seeing anything, so scripts can't use up the new-game limit.
- **Tournaments:** a whole hall is often behind one address, so these are roomier: 6,000 requests a minute per
  address, and 100 wrong codes in 15 minutes before new codes from it are refused (tournaments already in use
  are still answered). Settings: `Tournaments__RequestsPerMinute`, `Tournaments__FailedCodesAllowed`,
  `Tournaments__LockoutMinutes`, `Tournaments__LookupsPerMinute`. The API must run as one instance, as before.
- **One tournament can't disturb the others:** its organizer may save 600 items a minute (drawing a round saves one
  per table), and its players and judges 600 more; all tournaments together 4,000 (more
  than a database with 400 RU/s keeps up with: raise its throughput if the app gets that busy). One player's phone may declare
  40 times a minute. Settings: `Tournaments__ChangesPerMinute`, `Tournaments__ChangesPerMinuteInAll`,
  `Tournaments__CallsPerMinute`.
- **Made-up keys, ids and codes** are looked up from an allowance of their own (300 a minute per address, 1,200 in all), so they
  can't use up what tournaments being played need. Settings: `Tournaments__StrangersLookupsPerMinute`,
  `Tournaments__StrangersLookupsPerMinuteInAll`.
- **Entries:** 200 a minute per address, so that a full hall can enter at once (`Tournaments__EntriesPerMinute`). The organizer can choose to let each player in.
- **Judge calls** always show on the judges' pages, but notify their phones at most 3 times in 90 seconds per table, 30 times a minute
  per tournament and 1,200 phones a minute in all. Settings: `Tournaments__AlertsPerTable`,
  `Tournaments__AlertsPerMinute`, `Tournaments__AlertsPerMinuteInAll`.
- **Judge codes:** an address that tries 100 different wrong ones in 15 minutes isn't believed for the rest of that time,
  except phones that used the right one before.
- **Live connections:** at most 600 open at a time per address and 5,000 in all, and 60 messages a minute on each. A page
  that gets none asks every few seconds instead. Settings: `Live__ConnectionsPerAddress`, `Live__ConnectionsInAll`,
  `Live__MessagesPerMinute`.
- **Values are capped:** a hand is worth at most 100,000 and a payment at most 400,000, so totals can't overflow.
- **Expiry:** every game is deleted 14 days after its last change.

The limits are app settings: `Keepers__KeepDays`, `Keepers__RequestsPerMinute`, `Keepers__NewGamesPerHour`,
`Keepers__NewGamesPerHourInAll`, `Keepers__NewTournamentsPerHour`, `Keepers__NewTournamentsPerHourInAll`, `Keepers__SavesPerMinutePerGame`, `Keepers__SavesPerMinuteInAll` and
`Keepers__ReadsPerMinuteInAll`.

### Taking a tournament down

Anyone can make a tournament, so whoever runs the server can delete one by its code:

1. Open `/owner` on the site, then **Set up the owner key → Make a key**. Keep a copy in a password manager.
2. In the Azure portal: the web app → Settings → Environment variables → add `Owner__Key` with that key, and apply. The
   app restarts, so not during a tournament.
3. To delete a tournament, open `/owner`, look up its code, enter the key and tap **Delete this tournament** twice. It
   and its tables are gone for everyone at once, and can't be brought back.

Without `Owner__Key` nobody can do this. An address that tries 10 wrong keys is refused for 15 minutes. Reports come to
`report@mjkeeper.win` (see the terms page), which Cloudflare Email Routing forwards to the owner's inbox: **Email Routing →
Add records and enable**, then **Routing rules → Create address**. The domain may have only one SPF record, so remove
`v=spf1 -all` first; the DMARC and DKIM records can stay.

## How the table code is protected

The code is the only thing that opens a table without its keeper key, so the API guards it:

- **Hard to guess:** 8 characters from 31 letters and digits (about 850 billion codes), made by the
  server with a secure random generator. The phone can't choose its own.
- **Guessing is shut out:** an address that tries 10 wrong codes is refused for 15 minutes, even for the right
  code. IPv6 addresses count by /56, since one customer often has many /64 blocks.
- **No flooding:** each address may make 1,200 requests a minute (with a live connection a page asks only when
  something changed; without one a display asks every 2 seconds, a phone every 5), and the database is asked at most 600 times a minute for all guests together; a table that
  many people watch is answered from memory for a few seconds. Changes from guests' phones have a limit of their own: 200 a
  minute per address and 600 in all (`Guests__ChangesPerMinute`, `Guests__ChangesPerMinuteInAll`).
- **The live connection tells nothing by itself:** it only says that something changed, and the page then asks for it as
  usual. Following a table needs its code (wrong ones count as guesses), and only this site's pages may connect.
- **Tournament players' own codes** work once: after that only the phone that used one can use it again, so a code seen by
  others is worth nothing once its player has entered. In a link or QR code it stands after a `#`, which browsers don't send.
- **Read only, and only the table:** guests get the players, scores and hands. Not the game's id or
  anything about its keeper, and nothing else in the API (all other calls need the game's keeper key).
- **Short-lived:** a code works until 24 hours after the table's last change, or until the scorekeeper
  changes it or deletes the session.

The limits are app settings: `Guests__FailedCodesAllowed`, `Guests__LockoutMinutes`,
`Guests__RequestsPerMinute`, `Guests__LookupsPerMinute` and `Guests__ViewHours`. Behind App Service the
caller's address comes from the `X-Forwarded-For` header, which the deployment turns on with
`ASPNETCORE_FORWARDEDHEADERS_ENABLED`. When that address is one of Cloudflare's, the API takes the player's
own address from Cloudflare's `CF-Connecting-IP` header instead (from anyone else that header is ignored),
so the limits still count players, not Cloudflare's servers.

## Own domain and Cloudflare

The site runs at `https://mjkeeper.win` (GitHub Pages custom domain, DNS on Cloudflare).

**Before the switch.** Keeper keys, games on the phone and photos are stored per web address, so they
don't follow the site to the new domain. Write down the key (home page → Your key → Show) and type it in
on the new site to get the cloud games back.

**GitHub Pages.**
1. Verify the domain first: your GitHub account's **Settings → Pages → Add a domain**. This stops anyone
   else from claiming it on GitHub Pages.
2. In Cloudflare DNS, point `mjkeeper.win` at GitHub Pages (A records `185.199.108.153`, `.109.153`,
   `.110.153`, `.111.153`, and `www` as a CNAME to `alexpung.github.io`), **DNS only** (grey cloud) for now.
   No wildcard records.
3. Repository **Settings → Pages → Custom domain**: `mjkeeper.win`. Once the certificate is issued, tick
   **Enforce HTTPS**.
4. Re-run **Build and deploy to GitHub Pages**: it sees the custom domain and builds for `/` instead of
   `/Mahjong-session-keeper/`.
5. Optional, afterwards: switch the records to **Proxied** (orange cloud) with SSL/TLS mode **Full (strict)**,
   **Always Use HTTPS** on, and a cache rule for `/_framework/*` and `/models/*` (the two detection models are
   about 11 MB each, so this saves GitHub bandwidth). A Transform Rule can add `X-Frame-Options: DENY`,
   `Referrer-Policy: strict-origin-when-cross-origin` and `Permissions-Policy: camera=(self)`.

**The API's allowed origins.** The deployed App Service has its own `Cors__AllowedOrigins` app setting, which
wins over `appsettings.json`. Set it to `https://mjkeeper.win,https://www.mjkeeper.win,https://alexpung.github.io`
(Azure portal → the web app → Settings → Environment variables), or the new site can't save.

**Content Security Policy.** GitHub Pages can't send headers, so the Pages workflow adds a CSP meta tag
(`tools/pages/add-csp.mjs`): scripts only from the site (and Turnstile), connections only to the site and
`API_BASE_URL`. If the API moves, change `API_BASE_URL` and the policy follows.

**Turnstile (optional).** In Cloudflare: **Turnstile → Add widget**, hostname `mjkeeper.win`, mode Managed.
Put the site key in the GitHub variable `TURNSTILE_SITE_KEY` and the secret key in the App Service setting
`Turnstile__SecretKey`. Then deploy both. Without the secret the API doesn't check.

**The API behind Cloudflare (optional).** Proxying the API through Cloudflare only protects it if the
`azurewebsites.net` address refuses everyone else: add App Service access restrictions that allow only
Cloudflare's ranges (https://www.cloudflare.com/ips/). The F1 plan can't take a custom domain, so
`api.mjkeeper.win` needs B1 or a small Cloudflare Worker in front. A Cloudflare rate-limiting rule on
`/api/*` (per IP, for example 100 requests in 10 seconds) then stops floods before they reach Azure.

## What is stored, and where

- **Games:** player names (as typed in), settings, scores and every hand result. A won hand also keeps
  the winning hand: its tiles, melds, winning tile and the scored patterns. Each game is one item in the
  Cosmos DB container `sessions`, with the hash of its keeper key, its table code and a `ttl` field: Cosmos
  DB deletes it 14 days after its last save. It is saved after every change, so nothing is lost if the
  phone's battery dies. About 6 KB for a 16-hand game. No email, account or IP address is stored.
- **Looking at the data:** account keys are off, so to browse it in the portal's **Data Explorer**, give
  yourself read access once (use `…-000000000002` instead for read and write):

  ```bash
  az cosmosdb sql role assignment create -g <cosmos-resource-group> -a <cosmos-account> --scope / \
    --role-definition-id 00000000-0000-0000-0000-000000000001 \
    --principal-id $(az ad signed-in-user show --query id -o tsv)
  ```
- **On the phone:** the keeper key and the last 60 games in the browser's local storage, and the hand
  photos in its IndexedDB, deleted after 60 days.
- Nothing is sent anywhere else. Photos of hands never leave the phone, unless you share them.

## Running it locally

Run locally, the API keeps games as JSON files in `src/MahjongSessionKeeper.Api/data`. To use
the Cosmos DB emulator instead (needs Docker):

```bash
docker run -d -p 8081:8081 mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview
# The emulator's published key, the same for everyone.
export Cosmos__ConnectionString='AccountEndpoint=http://localhost:8081/;AccountKey=C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==;'
```

With a connection string the API creates the database and container itself. The same variable, as
`COSMOS_TEST_CONNECTION_STRING`, runs the Cosmos DB tests, which are skipped without it.

```bash
# API on http://localhost:5080
dotnet run --project src/MahjongSessionKeeper.Api

# App on http://localhost:5188, pointed at the local API
cat > src/MahjongSessionKeeper.App/wwwroot/appsettings.Development.json <<'JSON'
{ "Api": { "BaseUrl": "http://localhost:5080" } }
JSON
dotnet run --project src/MahjongSessionKeeper.App
```

`appsettings.Development.json` is ignored by git.
