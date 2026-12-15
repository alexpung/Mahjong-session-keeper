// The score-sharing API on Azure App Service (Linux). Deploy once with:
//   az deployment group create -g <resource-group> -f infra/main.bicep -p appName=<globally-unique-name> \
//     googleClientId=<id>.apps.googleusercontent.com allowedEmails='you@gmail.com,friend@gmail.com'
// Sessions are kept in Azure Cosmos DB: a new serverless account by default, or a database added to an
// existing account (e.g. the MttTracker's free-tier one) with createCosmosAccount=false. See docs/BIG-SCREEN-SETUP.md.

@description('Web app name: becomes https://<appName>.azurewebsites.net, so it must be unique across Azure.')
@minLength(2)
@maxLength(60)
param appName string

@description('Region for the app.')
param location string = resourceGroup().location

@description('OAuth client ID of the web app (Google Cloud console), ending in .apps.googleusercontent.com.')
param googleClientId string

@description('Google accounts allowed to sign in, separated by commas. Can be changed later in the app settings.')
param allowedEmails string

@description('Web origins allowed to call the API: the GitHub Pages site.')
param allowedOrigins string = 'https://alexpung.github.io'

@description('App Service plan size. F1 is free (sleeps when idle, 60 CPU minutes a day); B1 is always on.')
@allowed(['F1', 'B1', 'B2'])
param sku string = 'F1'

@description('Cosmos DB account for sessions. Empty: <appName>-db.')
param cosmosAccountName string = ''

@description('Resource group of the Cosmos DB account, if it isn\'t this one (e.g. the MttTracker\'s).')
param cosmosResourceGroup string = resourceGroup().name

@description('Create the Cosmos DB account (true), or use an existing one (false) and add a database to it.')
param createCosmosAccount bool = true

@description('A new account: Serverless (pay per request; pennies a month for a few tables) or FreeTier (only one per subscription).')
@allowed(['Serverless', 'FreeTier'])
param cosmosCapacity string = 'Serverless'

@description('Container throughput in RU/s on a provisioned account (free tier, or an existing one); 0 for an existing serverless account.')
param cosmosThroughput int = 400

var isFree = sku == 'F1'
var cosmosDatabase = 'MahjongSessionKeeper'
var cosmosContainer = 'sessions'

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: '${appName}-plan'
  location: location
  kind: 'linux'
  sku: {
    name: sku
  }
  properties: {
    reserved: true // Linux
  }
}

resource site 'Microsoft.Web/sites@2024-04-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned' // signs in to Cosmos DB: no database keys anywhere
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      webSocketsEnabled: true // live updates to the display
      alwaysOn: !isFree
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      healthCheckPath: isFree ? null : '/api/health'
    }
  }
}

module cosmos 'cosmos.bicep' = {
  name: 'cosmos'
  scope: resourceGroup(cosmosResourceGroup)
  params: {
    accountName: empty(cosmosAccountName) ? take(toLower('${appName}-db'), 44) : cosmosAccountName
    createAccount: createCosmosAccount
    location: location
    capacity: cosmosCapacity
    throughput: cosmosThroughput
    databaseName: cosmosDatabase
    containerName: cosmosContainer
    principalId: site.identity.principalId
  }
}

// Set apart from the site, because the Cosmos DB address is only known once the database exists.
resource settings 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: site
  name: 'appsettings'
  properties: {
    Auth__GoogleClientId: googleClientId
    Auth__AllowedEmails: allowedEmails
    Cors__AllowedOrigins: allowedOrigins
    Cosmos__Endpoint: cosmos.outputs.endpoint
    Cosmos__Database: cosmosDatabase
    Cosmos__Container: cosmosContainer
    // /home is the app's persistent storage: the sign-in keys live there.
    Storage__Directory: '/home/data'
    WEBSITES_ENABLE_APP_SERVICE_STORAGE: 'true'
    // The caller's real address comes in X-Forwarded-For; the guest limits count per address.
    ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true'
  }
}

// Deployments come from GitHub Actions with OpenID Connect, so basic publishing credentials stay off.
resource ftp 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource scm 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

@description('The API address: set it as the API_BASE_URL repository variable.')
output apiBaseUrl string = 'https://${site.properties.defaultHostName}'
