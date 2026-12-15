# Big-screen display: setup

The phone keeps score as before. When it is signed in, every change is sent to a small API on
Azure, which saves the session, winning hands included, in an Azure Cosmos DB database. Each saved
session gets a **table code** (like `7K9Y-83AB`). With that code, a computer can show the table full
screen (`https://alexpung.github.io/Mahjong-session-keeper/display`) and guests can follow it on their
phones (`…/watch`), without signing in. Only the scorekeeper's phone signs in with Google, and only
the accounts on the API's allow list can keep score.

```
iPhone (scores, photos) ──PUT session──▶ API on Azure App Service ◀──table code, read only── computer (/display)
          └──────── Google sign-in ───────────┘   checks allow list  ◀──table code, read only── guests' phones (/watch)
                                                         │
                                                  Azure Cosmos DB (sessions and winning hands)
```

Without this setup the app works exactly as before, with no sign-in and no display.

You need a Google account, an Azure subscription and admin rights on this GitHub repository.
Allow about 30 minutes. Steps 1–4 are once only.

**How this relates to MttTracker.** The security model is the same: the API is the real boundary,
it checks every request against an allow list kept in the app settings, and an empty list fails
closed (nobody gets in). Data goes to Cosmos DB in both, and this app can share the MttTracker's
Cosmos DB account (see step 2). The difference is the sign-in. MttTracker uses Static Web Apps' built-in
GitHub login, but Static Web Apps only has GitHub and Microsoft sign-in built in. Google needs its
custom authentication, which is only on the Standard plan (about $9 a month). So here the API
checks the Google sign-in itself, which works on the free App Service plan and keeps the app on
GitHub Pages.

> The commands below are written for **bash**. In Windows PowerShell, use `$VAR = "value"` and a
> backtick `` ` `` for line continuation, or run them in Git Bash or the Azure Cloud Shell.

## 1. Google sign-in client

1. Open the [Google Cloud console](https://console.cloud.google.com/), and create a project (any name).
2. **APIs & Services → OAuth consent screen**: choose *External*, then fill in the app name and your email.
   The app only asks for name and email, so no Google review is needed.
   - While it is in *Testing* mode, only accounts listed under **Test users** can sign in, so add every
     player who will sign in there. Alternatively, choose **Publish app**; the API's allow list still decides who gets in.
3. **APIs & Services → Credentials → Create credentials → OAuth client ID**:
   - Application type: **Web application**
   - Authorized JavaScript origins: `https://alexpung.github.io`
     (add `http://localhost:5188` too if you want to try it locally)
   - No redirect URIs are needed.
4. Copy the **Client ID** (`…apps.googleusercontent.com`). It isn't secret.

## 2. Azure resources

With the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli):

```bash
az login
az group create -n mahjong-rg -l westeurope            # any region near you

# Pick an app name that is unique across Azure; it becomes https://<name>.azurewebsites.net
az deployment group create -g mahjong-rg -f infra/main.bicep \
  -p appName=<your-app-name> \
     googleClientId=<client-id>.apps.googleusercontent.com \
     allowedEmails='you@gmail.com,friend@gmail.com'
```

> **First time on a subscription?** If you see `MissingSubscriptionRegistration`, register the
> providers once (takes a minute) and run the deployment again:
> `az provider register --namespace Microsoft.Web` and `az provider register --namespace Microsoft.DocumentDB`

The output `apiBaseUrl` is the API address. This creates:
- a free **F1** Linux App Service plan;
- a web app running .NET 10, with WebSockets on, HTTPS only, and FTP and basic publishing credentials off;
- a **serverless** Cosmos DB account `<your-app-name>-db` with a database `MahjongSessionKeeper` and a
  container `sessions`. Serverless is billed per request: a game night is a few hundred small writes, so
  expect pennies a month. Account keys are turned off;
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
     googleClientId=<client-id>.apps.googleusercontent.com \
     allowedEmails='you@gmail.com,friend@gmail.com' \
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
60 CPU minutes a day, plenty for a game night. For instant responses, deploy with `-p sku=B1`
(always on, a few pounds or dollars a month).

## 3. Let GitHub deploy to Azure (no passwords)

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

## 4. Repository settings

In GitHub: **Settings → Secrets and variables → Actions**.

| Kind | Name | Value |
|---|---|---|
| Secret | `AZURE_CLIENT_ID` | from step 3 |
| Secret | `AZURE_TENANT_ID` | from step 3 |
| Secret | `AZURE_SUBSCRIPTION_ID` | from step 3 |
| Variable | `AZURE_WEBAPP_NAME` | your app name |
| Variable | `API_BASE_URL` | `https://<your-app-name>.azurewebsites.net` |
| Variable | `GOOGLE_CLIENT_ID` | the client ID from step 1 |

Then deploy both parts:
1. **Actions → Deploy API to Azure → Run workflow**. It runs the tests, deploys, and checks `/api/health`.
2. **Actions → Build and deploy to GitHub Pages → Run workflow** on `main`, so the site picks up the API address.

After that, both deploy themselves on every push to `main`. The API redeploys only when its code changes.

## Using it

- **Phone (scorekeeper):** open the site, tap **Sign in with Google**, and start a session as usual.
  Under the title the scoreboard shows "Saved · live on the display" and the table code, with the
  addresses to type it into.
  - If the page reloads or the phone runs out of battery, the home page offers to carry on the saved session.
  - **Change the code** makes a new one; the old code stops working at once (on the display and on guests' phones).
- **Computer:** open `/display` (on the home page: *on a TV or monitor*), enter the table code (or open `/display/<code>` directly), and press **Full screen**. A big screen that opens the guest page `/watch` is sent to the display too; add `?view=phone` to keep the phone layout.
  - The top-left corner shows the time, or in a timed session the time left.
  - The centre shows the hand in play (東一局 / East 1) and the last result.
  - **Table info** opens a menu with the code, the session, the standings, the hands so far and who has won and dealt in.
  - **English / 中文 / 中文 + English** sets the display's language. It is kept on that computer.
  - **Rotate seats** turns the layout until each name faces the right player. **Another table** switches to a different code.
  - When a hand is won, a win screen takes over for 20 seconds. It shows the winner and who dealt in, the winning hand (left out when the scorekeeper picked the patterns instead of entering the tiles), each pattern and the score. Tap or press any key to close it sooner. Guests watching on a phone don't get it by itself: they tap the last hand on their page to open it, and tap again to close it. To see it without a game, open `/display?demo=win` (or `?demo=selfdrawn`).
  - The screen is kept awake while the page is open.
- **Guests:** open `/watch` on a phone (the home page links to it) and enter the code. They see the
  scores, the last hand, the standings, every hand so far and the clock, updated every few seconds.
- Only the account that started a session can change it. The display and guests can only look.

## How the table code is protected

The code is the only thing that opens a table without signing in, so the API guards it:

- **Hard to guess:** 8 characters from 31 letters and digits (about 850 billion codes), made by the
  server with a secure random generator. The phone can't choose its own.
- **Guessing is shut out:** an address that tries 10 wrong codes is refused for 15 minutes, even for the right code.
- **No flooding:** each address may make 180 requests a minute (a display asks every 2 seconds, a phone
  every 5), and the database is asked at most 600 times a minute for all guests together; a table that
  many people watch is answered from memory for a few seconds.
- **Read only, and only the table:** guests get the players, scores and hands. Not the scorekeeper's name
  or email, not the session's id, and nothing else in the API (all other calls need a Google sign-in).
- **Short-lived:** a code works until 24 hours after the table's last change, or until the scorekeeper
  changes it or deletes the session.

The limits are app settings: `Guests__FailedCodesAllowed`, `Guests__LockoutMinutes`,
`Guests__RequestsPerMinute`, `Guests__LookupsPerMinute` and `Guests__ViewHours`. Behind App Service the
caller's address comes from the `X-Forwarded-For` header, which the deployment turns on with
`ASPNETCORE_FORWARDEDHEADERS_ENABLED`.

## Managing who can sign in

The allow list is the `Auth__AllowedEmails` app setting: comma-separated, not case-sensitive. It is
checked on every request, so removing an address locks that account out at once. If it's empty,
nobody can sign in. Refusals are logged with the email address that was refused, so a typo is easy
to spot. To see them, turn on the web app → **Monitoring → App Service logs → Application logging:
File System** once, then open **Monitoring → Log stream**.

```bash
az webapp config appsettings set -g mahjong-rg -n <your-app-name> \
  --settings Auth__AllowedEmails='you@gmail.com,friend@gmail.com,new@gmail.com'
```

Or use the Azure portal: the web app → **Settings → Environment variables**.

## What is stored, and where

- **Sessions:** player names, settings, scores and every hand result, with the Google name and email of
  the person keeping score. A won hand also keeps the winning hand: its tiles, melds, winning tile and
  the scored patterns. Each session is one item in the Cosmos DB container `sessions`, saved after every
  change, so nothing is lost if the phone's battery dies. Sessions are kept until you delete them;
  the home page offers to carry on those changed in the last 7 days. Each session also keeps its table code.
- **Looking at the data:** account keys are off, so to browse it in the portal's **Data Explorer**, give
  yourself read access once (use `…-000000000002` instead for read and write):

  ```bash
  az cosmosdb sql role assignment create -g <cosmos-resource-group> -a <cosmos-account> --scope / \
    --role-definition-id 00000000-0000-0000-0000-000000000001 \
    --principal-id $(az ad signed-in-user show --query id -o tsv)
  ```
- **Sign-in:** the API checks the Google token once, then issues its own token, valid for 30 days
  (`Auth__TokenLifetimeDays`). The browser keeps it in local storage. The keys that protect these
  tokens are in `/home/data/keys` on the web app (App Service's persistent storage).
- Nothing is sent anywhere else. Photos of hands never leave the phone.

## Running it locally

Run locally, the API keeps sessions as JSON files in `src/MahjongSessionKeeper.Api/data`. To use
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
export Auth__GoogleClientId=<client-id>.apps.googleusercontent.com
export Auth__AllowedEmails=you@gmail.com
dotnet run --project src/MahjongSessionKeeper.Api

# App on http://localhost:5188, pointed at the local API
cat > src/MahjongSessionKeeper.App/wwwroot/appsettings.Development.json <<'JSON'
{ "Api": { "BaseUrl": "http://localhost:5080", "GoogleClientId": "<client-id>.apps.googleusercontent.com" } }
JSON
dotnet run --project src/MahjongSessionKeeper.App
```

Add `http://localhost:5188` to the client's authorized JavaScript origins (step 1) for local sign-in.
`appsettings.Development.json` is ignored by git.
