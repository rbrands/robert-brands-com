param location string
param appName string
param planId string
param vaultUri string
param insightsResourceId string
@secure()
param insightsConnectionString string
param cosmosEndpoint string
param cosmosDatabaseName string
param cosmosContainerName string
param markdownStorageEndpoint string
param markdownStorageContainerName string
param tenantId string
param azureAdClientId string
param azureAdDomain string
param azureAdInstance string
param azureAdCallbackPath string
param recaptchaSiteKey string
param useAzureAdClientSecret bool
param tags object

var settings = [
  { name: 'SiteDB__EndPointUrl', value: cosmosEndpoint }
  { name: 'SiteDB__DatabaseName', value: cosmosDatabaseName }
  { name: 'SiteDB__CollectionName', value: cosmosContainerName }
  { name: 'SiteDB__CreateIfNotExists', value: 'false' }
  { name: 'MarkdownStorage__Endpoint', value: markdownStorageEndpoint }
  { name: 'MarkdownStorage__ContainerName', value: markdownStorageContainerName }
  { name: 'AzureAd__Instance', value: azureAdInstance }
  { name: 'AzureAd__Domain', value: azureAdDomain }
  { name: 'AzureAd__TenantId', value: tenantId }
  { name: 'AzureAd__ClientId', value: azureAdClientId }
  { name: 'AzureAd__CallbackPath', value: azureAdCallbackPath }
  { name: 'RecaptchaSettings__SiteKey', value: recaptchaSiteKey }
  { name: 'RecaptchaSettings__SecretKey', value: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/robert-brands-recaptcha-secret)' }
  { name: 'TinyMCE__ApiKey', value: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/robert-brands-tinymce-api-key)' }
  { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insightsConnectionString }
]
var clientSecretSetting = useAzureAdClientSecret ? [
  { name: 'AzureAd__ClientSecret', value: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/robert-brands-azuread-client-secret)' }
] : []
var allSettings = concat(settings, clientSecretSetting)
var productionSettings = concat([{ name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }], allSettings)
var slotSettings = concat([{ name: 'ASPNETCORE_ENVIRONMENT', value: 'Staging' }], allSettings)
var config = {
  linuxFxVersion: 'DOTNETCORE|10.0'
  appCommandLine: 'dotnet robert-brands-com.dll'
  alwaysOn: true
  http20Enabled: true
  minTlsVersion: '1.2'
  ftpsState: 'Disabled'
  healthCheckPath: '/health'
}
resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  tags: union(tags, { 'hidden-link: /app-insights-resource-id': insightsResourceId })
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: planId
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: union(config, { appSettings: productionSettings })
  }
}
resource slots 'Microsoft.Web/sites/slots@2023-12-01' = [for slot in ['dev', 'staging']: {
  parent: site
  name: slot
  location: location
  kind: 'app,linux'
  tags: union(tags, { environment: slot, 'hidden-link: /app-insights-resource-id': insightsResourceId })
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: planId
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: union(config, { appSettings: slotSettings })
  }
}]
resource sticky 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: site
  name: 'slotConfigNames'
  properties: {
    appSettingNames: [for setting in productionSettings: setting.name]
  }
}
output productionUrl string = 'https://${site.properties.defaultHostName}'
output devUrl string = 'https://${slots[0].properties.defaultHostName}'
output stagingUrl string = 'https://${slots[1].properties.defaultHostName}'
output productionPrincipalId string = site.identity.principalId
output devPrincipalId string = slots[0].identity.principalId
output stagingPrincipalId string = slots[1].identity.principalId
