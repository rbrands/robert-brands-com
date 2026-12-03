param location string
param accountName string
param containerName string
param tags object

resource account 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: accountName
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: true
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}
resource service 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: account
  name: 'default'
}
resource container 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: service
  name: containerName
  properties: { publicAccess: 'None' }
}
resource images 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = if (containerName != 'images') {
  parent: service
  name: 'images'
  properties: { publicAccess: 'Blob' }
}
resource downloads 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = if (containerName != 'downloads') {
  parent: service
  name: 'downloads'
  properties: { publicAccess: 'Blob' }
}
