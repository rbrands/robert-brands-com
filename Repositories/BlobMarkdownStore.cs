using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;

namespace robert_brands_com.Repositories;

public interface IMarkdownStore
{
    Task<string> ReadAsync(string blobName, CancellationToken cancellationToken);
}

public sealed class BlobMarkdownStore(BlobContainerClient container) : IMarkdownStore
{
    public async Task<string> ReadAsync(string blobName, CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(blobName).DownloadContentAsync(cancellationToken);
            return response.Value.Content.ToString();
        }
        catch (RequestFailedException error) when (error.Status == 404 && error.ErrorCode == "BlobNotFound")
        {
            return null;
        }
    }
}
