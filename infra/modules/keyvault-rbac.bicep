param vaultName string
param principalId string
param useAzureAdClientSecret bool

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: vaultName
}
var names = useAzureAdClientSecret ? [
  'robert-brands-recaptcha-secret'
  'robert-brands-tinymce-api-key'
  'robert-brands-azuread-client-secret'
] : [
  'robert-brands-recaptcha-secret'
  'robert-brands-tinymce-api-key'
]
resource secrets 'Microsoft.KeyVault/vaults/secrets@2023-07-01' existing = [for secret in names: {
  parent: vault
  name: secret
}]
var roleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
resource roles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (secret, i) in names: {
  name: guid(vault.id, secret, principalId, roleId)
  scope: secrets[i]
  properties: {
    principalId: principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: roleId
  }
}]
