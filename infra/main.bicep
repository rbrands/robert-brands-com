targetScope = 'resourceGroup'

param location string
@allowed([
  'app'
  'roles'
])
param phase string = 'app'
param principalIds array = []
param tags object = {
  environment: 'prod'
  'managed-by': 'robert-brands-linux-bicep'
  project: 'robert-brands-com'
  tier: 'application'
}
param centralResourceGroupName string
param appResourceGroupName string
param appName string
param siteHostName string
param planName string
param keyVaultName string
param appInsightsName string
param cosmosSubscriptionId string
param cosmosResourceGroupName string
param cosmosAccountName string
param cosmosDatabaseName string
param cosmosContainerName string
param cosmosEndpoint string
param markdownStorageAccountName string
param markdownStorageContainerName string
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

module usageWorkbook 'modules/usage-workbook.bicep' = if (phase == 'app') {
  name: 'usage-workbook'
  scope: resourceGroup(appResourceGroupName)
  params: {
    location: location
    siteHostName: siteHostName
    insightsResourceId: insights.id
    tags: union(tags, { 'managed-by': 'robert-brands-linux-bicep' })
  }
}

module markdownStorage 'modules/markdown-storage.bicep' = if (phase == 'app') {
  name: 'markdown-storage'
  scope: resourceGroup(appResourceGroupName)
  params: {
    location: location
    accountName: markdownStorageAccountName
    containerName: markdownStorageContainerName
    tags: union(tags, { 'managed-by': 'robert-brands-linux-bicep' })
  }
}

module app 'modules/app-service.bicep' = if (phase == 'app') {
  name: 'linux-site'
  scope: resourceGroup(appResourceGroupName)
  params: {
    location: location
    appName: appName
    planId: plan.id
    vaultUri: vault.properties.vaultUri
    insightsResourceId: insights.id
    insightsConnectionString: insights.properties.ConnectionString
    cosmosEndpoint: cosmosEndpoint
    cosmosDatabaseName: cosmosDatabaseName
    cosmosContainerName: cosmosContainerName
    markdownStorageEndpoint: 'https://${markdownStorageAccountName}.blob.${environment().suffixes.storage}'
    markdownStorageContainerName: markdownStorageContainerName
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

module cosmosRoles 'modules/cosmos-rbac.bicep' = [for (principalId, i) in principalIds: if (phase == 'roles') {
  name: 'cosmos-role-${i}'
  scope: resourceGroup(cosmosSubscriptionId, cosmosResourceGroupName)
  params: {
    accountName: cosmosAccountName
    databaseName: cosmosDatabaseName
    containerName: cosmosContainerName
    principalId: principalId
  }
}]
module vaultRoles 'modules/keyvault-rbac.bicep' = [for (principalId, i) in principalIds: if (phase == 'roles') {
  name: 'vault-role-${i}'
  scope: resourceGroup(centralResourceGroupName)
  params: {
    vaultName: keyVaultName
    principalId: principalId
    useAzureAdClientSecret: useAzureAdClientSecret
  }
}]
module markdownRoles 'modules/markdown-storage-rbac.bicep' = [for (principalId, i) in principalIds: if (phase == 'roles') {
  name: 'markdown-role-${i}'
  scope: resourceGroup(appResourceGroupName)
  params: {
    accountName: markdownStorageAccountName
    containerName: markdownStorageContainerName
    principalId: principalId
  }
}]

output productionUrl string = phase == 'app' ? app!.outputs.productionUrl : ''
output devUrl string = phase == 'app' ? app!.outputs.devUrl : ''
output stagingUrl string = phase == 'app' ? app!.outputs.stagingUrl : ''
output productionPrincipalId string = phase == 'app' ? app!.outputs.productionPrincipalId : ''
output devPrincipalId string = phase == 'app' ? app!.outputs.devPrincipalId : ''
output stagingPrincipalId string = phase == 'app' ? app!.outputs.stagingPrincipalId : ''
