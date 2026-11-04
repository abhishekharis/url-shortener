// URL shortener on Azure: App Service (Linux, .NET 10) + Azure SQL + Application Insights.
// Deploy with:  az deployment group create -g <rg> -f infra/main.bicep -p infra/main.bicepparam

@description('Short name used as the prefix for every resource (letters, digits, hyphens).')
@minLength(3)
@maxLength(20)
param appName string = 'shorty'

param location string = resourceGroup().location

@description('App Service plan size. F1 is free but has no Always On, so the first request after idle is slow.')
@allowed(['F1', 'B1', 'B2', 'S1'])
param appServiceSku string = 'B1'

@description('SQL administrator login (used only by the app, via the connection string).')
param sqlAdminLogin string = 'shortyadmin'

@secure()
@description('SQL administrator password. Must meet Azure SQL complexity rules.')
param sqlAdminPassword string

@secure()
@description('Secret salt for hashing client IPs in click records. Any long random string.')
param ipHashSalt string

@description('Serverless Azure SQL, which pauses when idle (first request after a pause takes a few seconds).')
param sqlSkuName string = 'GP_S_Gen5_1'

var uniqueSuffix = uniqueString(resourceGroup().id)
var siteName = '${appName}-${uniqueSuffix}'
var sqlServerName = '${appName}-sql-${uniqueSuffix}'
var databaseName = 'UrlShortener'

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${appName}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${appName}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: sqlServerName
  location: location
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

// "0.0.0.0" is Azure's shorthand for "other Azure services", which is how App Service reaches the server.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: databaseName
  location: location
  sku: {
    name: sqlSkuName
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 1
  }
  properties: {
    autoPauseDelay: 60
    minCapacity: json('0.5')
    maxSizeBytes: 2147483648 // 2 GB is plenty for a link shortener
    requestedBackupStorageRedundancy: 'Local'
  }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${appName}-plan'
  location: location
  kind: 'linux'
  sku: { name: appServiceSku }
  properties: { reserved: true }
}

resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: siteName
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: appServiceSku != 'F1'
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      healthCheckPath: '/health'
      appSettings: [
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
        {
          name: 'ConnectionStrings__Default'
          value: 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${databaseName};User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;'
        }
        { name: 'Clicks__IpHashSalt', value: ipHashSalt }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
        // /home is persistent storage on App Service for Linux, so antiforgery/TempData keys survive restarts and deploys.
        { name: 'DataProtection__KeysPath', value: '/home/dataprotection-keys' }
      ]
    }
  }
  dependsOn: [database, allowAzureServices]
}

output siteName string = site.name
output siteUrl string = 'https://${site.properties.defaultHostName}'
output sqlServerFqdn string = sqlServer.properties.fullyQualifiedDomainName
