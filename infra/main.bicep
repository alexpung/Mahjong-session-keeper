// The score-sharing API on Azure App Service (Linux). Deploy once with:
//   az deployment group create -g <resource-group> -f infra/main.bicep -p appName=<globally-unique-name> \
//     googleClientId=<id>.apps.googleusercontent.com allowedEmails='you@gmail.com,friend@gmail.com'
// See docs/BIG-SCREEN-SETUP.md.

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

var isFree = sku == 'F1'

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
      appSettings: [
        { name: 'Auth__GoogleClientId', value: googleClientId }
        { name: 'Auth__AllowedEmails', value: allowedEmails }
        { name: 'Cors__AllowedOrigins', value: allowedOrigins }
        // /home is the app's persistent storage: saved sessions and sign-in keys live there.
        { name: 'Storage__Directory', value: '/home/data' }
        { name: 'WEBSITES_ENABLE_APP_SERVICE_STORAGE', value: 'true' }
      ]
    }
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
