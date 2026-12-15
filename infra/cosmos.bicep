// The Cosmos DB database for saved sessions, and the web app's permission to use it.
// Deployed by main.bicep into the resource group that holds (or will hold) the Cosmos DB account.

@description('Cosmos DB account name: new, or an existing one such as the MttTracker\'s.')
param accountName string

@description('Create the account (true) or add a database to an existing one (false).')
param createAccount bool

@description('Region for a new account.')
param location string

@description('A new account: "Serverless" (pay per request, pennies for a few tables) or "FreeTier" (the subscription\'s one free-tier account).')
@allowed(['Serverless', 'FreeTier'])
param capacity string

@description('Throughput for the container in RU/s, for an existing account with provisioned throughput; 0 for a serverless account.')
param throughput int

param databaseName string
param containerName string

@description('The web app\'s managed identity, given read and write access to this database only.')
param principalId string

var serverless = createAccount ? capacity == 'Serverless' : throughput == 0

resource newAccount 'Microsoft.DocumentDB/databaseAccounts@2024-11-15' = if (createAccount) {
  name: accountName
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    enableFreeTier: capacity == 'FreeTier'
    capabilities: capacity == 'Serverless' ? [{ name: 'EnableServerless' }] : []
    locations: [{ locationName: location, failoverPriority: 0, isZoneRedundant: false }]
    consistencyPolicy: { defaultConsistencyLevel: 'Session' }
    // Only Microsoft Entra identities (the app's managed identity, you in the portal): no account keys.
    disableLocalAuth: true
    minimalTlsVersion: 'Tls12'
    backupPolicy: {
      type: 'Periodic'
      periodicModeProperties: {
        backupIntervalInMinutes: 240
        backupRetentionIntervalInHours: 8
        backupStorageRedundancy: 'Local'
      }
    }
  }
}

// The account either way. It mustn't depend on newAccount: that is the same resource, and Azure turns
// down a deployment where a resource waits for itself. What needs the new account waits for it instead.
resource account 'Microsoft.DocumentDB/databaseAccounts@2024-11-15' existing = {
  name: accountName
}

resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-11-15' = {
  parent: account
  name: databaseName
  properties: {
    resource: { id: databaseName }
  }
  dependsOn: [newAccount]
}

resource container 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2024-11-15' = {
  parent: database
  name: containerName
  properties: {
    resource: {
      id: containerName
      partitionKey: { paths: ['/id'], kind: 'Hash' }
      // Time to live on, with no default: each game carries its own "ttl" (60 days from its last save),
      // after which Cosmos DB deletes it at no cost.
      defaultTtl: -1
      // Only the top-level fields are queried; the game itself (most of the bytes) needn't be indexed.
      indexingPolicy: {
        indexingMode: 'consistent'
        automatic: true
        includedPaths: [{ path: '/*' }]
        excludedPaths: [{ path: '/snapshot/*' }, { path: '/"_etag"/?' }]
      }
    }
    options: serverless ? {} : { throughput: throughput }
  }
}

// "Cosmos DB Built-in Data Contributor": read and write items, scoped to this database so the app
// can't touch anything else in a shared account.
resource dataContributor 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-11-15' = {
  parent: account
  name: guid(account.id, databaseName, principalId)
  properties: {
    roleDefinitionId: '${account.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'
    principalId: principalId
    scope: '${account.id}/dbs/${databaseName}'
  }
  dependsOn: [database]
}

output endpoint string = account.properties.documentEndpoint
