targetScope = 'subscription'

param location string
param tags object = {
  environment: 'prod'
  'managed-by': 'robert-brands-linux-bicep'
  project: 'robert-brands-com'
  tier: 'application'
}
param centralResourceGroupName string
param appResourceGroupName string
param appName string
param planName string
param keyVaultName string
param appInsightsName string
param cosmosSubscriptionId string
param cosmosResourceGroupName string
param cosmosAccountName string
param cosmosDatabaseName string
param cosmosContainerName string
param cosmosEndpoint string
param tenantId string
param azureAdClientId string
param azureAdDomain string
param azureAdInstance string
param azureAdCallbackPath string
param recaptchaSiteKey string
param useAzureAdClientSecret bool = false

resource plan 'Microsoft.Web/serverfarms@2023-12-01' existing = {
  name: planName
  scope: resourceGroup(centralResourceGroupName)
}
resource vault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: keyVaultName
  scope: resourceGroup(centralResourceGroupName)
}
resource insights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
  scope: resourceGroup(centralResourceGroupName)
}

module app 'modules/app-service.bicep' = {
  name: 'linux-site'
  scope: resourceGroup(appResourceGroupName)
  params: {
    location: location
    appName: appName
    planId: plan.id
    vaultUri: vault.properties.vaultUri
    insightsConnectionString: insights.properties.ConnectionString
    cosmosEndpoint: cosmosEndpoint
    cosmosDatabaseName: cosmosDatabaseName
    cosmosContainerName: cosmosContainerName
    tenantId: tenantId
    azureAdClientId: azureAdClientId
    azureAdDomain: azureAdDomain
    azureAdInstance: azureAdInstance
    azureAdCallbackPath: azureAdCallbackPath
    recaptchaSiteKey: recaptchaSiteKey
    useAzureAdClientSecret: useAzureAdClientSecret
    tags: union(tags, { 'managed-by': 'robert-brands-linux-bicep' })
  }
}

var principals = [
  app.outputs.productionPrincipalId
  app.outputs.devPrincipalId
  app.outputs.stagingPrincipalId
]
module cosmosRoles 'modules/cosmos-rbac.bicep' = [for i in range(0, 3): {
  name: 'cosmos-role-${i}'
  scope: resourceGroup(cosmosSubscriptionId, cosmosResourceGroupName)
  params: {
    accountName: cosmosAccountName
    databaseName: cosmosDatabaseName
    containerName: cosmosContainerName
    principalId: principals[i]
  }
}]
module vaultRoles 'modules/keyvault-rbac.bicep' = [for i in range(0, 3): {
  name: 'vault-role-${i}'
  scope: resourceGroup(centralResourceGroupName)
  params: {
    vaultName: keyVaultName
    principalId: principals[i]
    useAzureAdClientSecret: useAzureAdClientSecret
  }
}]

output productionUrl string = app.outputs.productionUrl
output devUrl string = app.outputs.devUrl
output stagingUrl string = app.outputs.stagingUrl
output productionPrincipalId string = app.outputs.productionPrincipalId
output devPrincipalId string = app.outputs.devPrincipalId
output stagingPrincipalId string = app.outputs.stagingPrincipalId
