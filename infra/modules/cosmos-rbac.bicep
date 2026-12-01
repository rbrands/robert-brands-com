param accountName string
param databaseName string
param containerName string
param principalId string

resource account 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' existing = {
  name: accountName
}
var dataScope = '${account.id}/dbs/${databaseName}/colls/${containerName}'
var contributor = '${account.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'
resource assignment 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-05-15' = {
  parent: account
  name: guid(account.id, dataScope, principalId, contributor)
  properties: {
    principalId: principalId
    roleDefinitionId: contributor
    scope: dataScope
  }
}
