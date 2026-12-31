param location string
param siteHostName string
param insightsResourceId string
param tags object

var template = loadJsonContent('../workbooks/usage.json')
var items = [for item in template.items: union(item, {
  content: item.type == 3 ? union(item.content, {
    query: replace(item.content.query, '__SITE_HOST_BASE64__', base64(siteHostName))
    timeContextFromParameter: 'TimeRange'
    crossComponentResources: [
      insightsResourceId
    ]
  }) : (item.type == 1 ? union(item.content, {
    json: replace(item.content.json, '__SITE_HOST__', siteHostName)
  }) : item.content)
})]

resource workbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  name: 'b6fbf3ee-5baa-4e51-8442-f57e6eb3f2a0'
  location: location
  kind: 'shared'
  tags: tags
  properties: {
    category: 'workbook'
    displayName: 'workbook-overview-${siteHostName}'
    sourceId: insightsResourceId
    serializedData: string(union(template, {
      items: items
      fallbackResourceIds: [
        insightsResourceId
      ]
    }))
  }
}
