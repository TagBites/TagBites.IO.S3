namespace TagBites.IO.S3;

/// <summary>
/// Exposes static methods for creating S3 file system.
/// </summary>
public class S3FileSystem
{
    private const string CloudflareR2HostSuffix = ".r2.cloudflarestorage.com";


    /// <summary>
    /// Creates an S3 file system.
    /// </summary>
    /// <param name="serviceUrl">The S3-compatible endpoint URL.</param>
    /// <param name="accessKey">The access key.</param>
    /// <param name="secretKey">The secret key.</param>
    /// <param name="bucketName">The name of the bucket.</param>
    /// <returns>An S3 file system contains the procedures that are used to perform file and directory operations.</returns>
    public static FileSystem Create(string serviceUrl, string accessKey, string secretKey, string bucketName)
    {
        return new FileSystem(new S3FileSystemOperations(serviceUrl, accessKey, secretKey, bucketName));
    }

    /// <summary>
    /// Creates an S3 file system pointed at a Cloudflare R2 bucket.
    /// </summary>
    /// <param name="accountId">The Cloudflare account ID.</param>
    /// <param name="accessKey">The access key.</param>
    /// <param name="secretKey">The secret key.</param>
    /// <param name="bucketName">The name of the bucket.</param>
    /// <returns>An S3 file system contains the procedures that are used to perform file and directory operations.</returns>
    public static FileSystem CreateCloudflareR2FileSystem(string accountId, string accessKey, string secretKey, string bucketName)
    {
        return Create(S3FileSystemOperations.HttpsSchemePrefix + accountId + CloudflareR2HostSuffix, accessKey, secretKey, bucketName);
    }
}
