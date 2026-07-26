using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using TagBites.IO.Operations;

namespace TagBites.IO.S3;
internal class S3FileSystemOperations : IFileSystemAsyncWriteOperations, IFileSystemMetadataSupport, IDisposable
{
    private readonly string _bucketName;
    private readonly IAmazonS3 _storageClient;
    private readonly bool _disablePayloadSigning;

    public char DirectorySeparator => '/';
    public string DirectorySeparatorString => "/";

    public string Kind => "s3";
    public string Name => _bucketName;

    #region IFileSystemOperationsMetadataSupport

    bool IFileSystemMetadataSupport.SupportsIsHiddenMetadata => false;
    bool IFileSystemMetadataSupport.SupportsIsReadOnlyMetadata => false;
    bool IFileSystemMetadataSupport.SupportsLastWriteTimeMetadata => false;

    #endregion

    public S3FileSystemOperations(string serviceUrl, string accessKey, string secretKey, string bucketName)
    {
        var credentials = new BasicAWSCredentials(accessKey, secretKey);
        _storageClient = new AmazonS3Client(credentials, new AmazonS3Config
        {
            ServiceURL = serviceUrl,
            // Path-style addressing works with self-hosted S3-compatible servers (e.g. MinIO); virtual-hosted-style doesn't.
            ForcePathStyle = true,
        });

        _bucketName = bucketName ?? throw new ArgumentNullException(nameof(bucketName));
        // AWS4Signer rejects DisablePayloadSigning over plain HTTP.
        _disablePayloadSigning = serviceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IFileSystemStructureLinkInfo?> GetLinkInfoAsync(string fullName)
    {
        try
        {
            return await GetLinkInfoCoreAsync(fullName);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            if (Path.HasExtension(fullName))
                return null;

            var correctFullName = GetCorrectDirectoryFullName(fullName);
            try
            {
                return await GetLinkInfoCoreAsync(correctFullName);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Intermediate directories have no marker object; treat as existing if anything shares the prefix.
                var listResponse = await _storageClient.ListObjectsV2Async(new ListObjectsV2Request
                {
                    BucketName = _bucketName,
                    Prefix = correctFullName,
                    MaxKeys = 1
                });

                return listResponse.S3Objects is { Count: > 0 } ? new DirectoryInfo(fullName) : null;
            }
        }
    }
    private async Task<IFileSystemStructureLinkInfo?> GetLinkInfoCoreAsync(string fullName)
    {
        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, fullName);
        return GetInfo(fullName, response);
    }

    public async Task ReadFileAsync(FileLink file, Stream stream)
    {
        var response = await _storageClient.GetObjectAsync(_bucketName, file.FullName);
        await using var responseStream = response.ResponseStream;
        await responseStream.CopyToAsync(stream);
        stream.Seek(0, SeekOrigin.Begin);
    }
    public async Task<IFileLinkInfo> WriteFileAsync(FileLink file, Stream stream, bool overwrite)
    {
        if (!overwrite && await FileExistsAsync(file.FullName))
            throw new IOException($"Unable to create a new file. File already exists: {file.FullName}");

        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = file.FullName,
            InputStream = stream,
            DisablePayloadSigning = _disablePayloadSigning
        };
        var result = await _storageClient.PutObjectAsync(request);

        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, file.FullName);
        return new FileInfo(file.FullName, response);
    }
    public async Task<IFileLinkInfo> MoveFileAsync(FileLink source, FileLink destination, bool overwrite)
    {
        if (!overwrite && await FileExistsAsync(destination.FullName))
            throw new IOException($"Unable to move a new file. File already exists: {destination.FullName}");

        await _storageClient.CopyObjectAsync(_bucketName, source.FullName, _bucketName, destination.FullName);
        await _storageClient.DeleteObjectAsync(_bucketName, source.FullName);

        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, destination.FullName);
        return new FileInfo(destination.FullName, response);
    }
    private async Task<bool> FileExistsAsync(string fullName)
    {
        try
        {
            await _storageClient.GetObjectMetadataAsync(_bucketName, fullName);
            return true;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }
    public async Task DeleteFileAsync(FileLink file) => await _storageClient.DeleteObjectAsync(_bucketName, file.FullName);

    public async Task<IFileSystemStructureLinkInfo> CreateDirectoryAsync(DirectoryLink directory)
    {
        var directoryFullName = GetCorrectDirectoryFullName(directory.FullName);
        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = directoryFullName,
            InputStream = new MemoryStream(Array.Empty<byte>()), // Provide an empty stream
            DisablePayloadSigning = _disablePayloadSigning
        };

        var result = await _storageClient.PutObjectAsync(request);

        var metadataRequest = new GetObjectMetadataRequest
        {
            BucketName = _bucketName,
            Key = directoryFullName
        };
        var metadataResponse = await _storageClient.GetObjectMetadataAsync(metadataRequest);
        return new DirectoryInfo(directory.FullName, metadataResponse);
    }
    public async Task<IFileSystemStructureLinkInfo> MoveDirectoryAsync(DirectoryLink source, DirectoryLink destination)
    {
        var sourceFullName = GetCorrectDirectoryFullName(source.FullName);
        var destinationFullName = GetCorrectDirectoryFullName(destination.FullName);

        // S3 has no atomic rename; every object under the source prefix is copied then deleted.
        var isTruncated = true;
        string? continuationToken = null;
        while (isTruncated)
        {
            var listRequest = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = sourceFullName,
                ContinuationToken = continuationToken
            };
            var listResponse = await _storageClient.ListObjectsV2Async(listRequest);

            // See GetLinksAsync for why S3Objects can be null (not just empty) on some servers.
            foreach (var s3Object in listResponse.S3Objects ?? new List<S3Object>())
            {
                var destinationKey = destinationFullName + s3Object.Key.Substring(sourceFullName.Length);
                await _storageClient.CopyObjectAsync(_bucketName, s3Object.Key, _bucketName, destinationKey);
                await _storageClient.DeleteObjectAsync(_bucketName, s3Object.Key);
            }

            continuationToken = listResponse.NextContinuationToken;
            isTruncated = listResponse.IsTruncated ?? false;
        }

        var metadataRequest = new GetObjectMetadataRequest
        {
            BucketName = _bucketName,
            Key = destinationFullName
        };
        var metadataResponse = await _storageClient.GetObjectMetadataAsync(metadataRequest);
        return new DirectoryInfo(destination.FullName, metadataResponse);
    }
    public async Task DeleteDirectoryAsync(DirectoryLink directory, bool recursive)
    {
        var directoryFullName = GetCorrectDirectoryFullName(directory.FullName);

        if (recursive)
        {
            var isTruncated = true;
            string? continuationToken = null;
            while (isTruncated)
            {
                var request = new ListObjectsV2Request
                {
                    BucketName = _bucketName,
                    Prefix = directoryFullName,
                    ContinuationToken = continuationToken
                };
                var response = await _storageClient.ListObjectsV2Async(request);

                // Some S3-compatible servers (e.g. MinIO) return a null list instead of empty for no results.
                if (response.S3Objects is { Count: > 0 })
                {
                    var deleteRequest = new DeleteObjectsRequest()
                    {
                        BucketName = _bucketName,
                        Objects = response.S3Objects.Select(x => new KeyVersion() { Key = x.Key }).ToList()
                    };
                    var deleteResponse = await _storageClient.DeleteObjectsAsync(deleteRequest);
                    if (deleteResponse.DeleteErrors is { Count: > 0 })
                    {
                        var keys = string.Join(", ", deleteResponse.DeleteErrors.Select(x => x.Key));
                        throw new IOException($"Failed to delete {deleteResponse.DeleteErrors.Count} object(s) while deleting directory: {keys}");
                    }
                }

                continuationToken = response.NextContinuationToken;
                isTruncated = response.IsTruncated ?? false;
            }
        }
        else
        {
            var request = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = directoryFullName,
            };
            var response = await _storageClient.ListObjectsV2Async(request);

            if (response.S3Objects?.Any(x => x.Key != directoryFullName) == true || response.CommonPrefixes?.Any() == true)
                throw new IOException("Folder is not empty.");

            var _ = await _storageClient.DeleteObjectAsync(_bucketName, directoryFullName);
        }
    }

    public async Task<IList<IFileSystemStructureLinkInfo>> GetLinksAsync(DirectoryLink directory, FileSystem.ListingOptions options)
    {
        var directoryFullName = GetCorrectDirectoryFullName(directory.FullName);
        options.RecursiveHandled = true;

        var isTruncated = true;
        string? continuationToken = null;
        var result = new List<IFileSystemStructureLinkInfo>();

        var delimiter = !options.Recursive ? DirectorySeparatorString : null;
        while (isTruncated)
        {
            var request = new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = directoryFullName,
                Delimiter = delimiter,
                ContinuationToken = continuationToken
            };
            var response = await _storageClient.ListObjectsV2Async(request);

            // Some S3-compatible servers (e.g. MinIO) return null instead of an empty list here.
            if (response.S3Objects is { Count: > 0 })
                result.AddRange(response.S3Objects.Where(x => x.Key != directoryFullName).Select(GetInfo));

            if (options is { Recursive: false, SearchForDirectories: true } && response.CommonPrefixes is { Count: > 0 })
            {
                foreach (var linkFullName in response.CommonPrefixes)
                {
                    var link = await GetLinkInfoAsync(linkFullName);
                    if (link != null)
                        result.Add(link);
                }
            }

            continuationToken = response.NextContinuationToken;
            isTruncated = response.IsTruncated ?? false;
        }

        return result;
    }
    public async Task<IFileSystemStructureLinkInfo> UpdateMetadataAsync(FileSystemStructureLink link, IFileSystemLinkMetadata metadata)
    {
        var obj = await _storageClient.GetObjectAsync(_bucketName, link.FullName);
        // The object was just successfully fetched, so response is never null here.
        return GetInfo(obj)!;
    }

    private static IFileSystemStructureLinkInfo? GetInfo(string fullName, GetObjectMetadataResponse response)
    {
        if (response == null)
            return null;

        if (fullName.EndsWith("/"))
            return new DirectoryInfo(fullName, response);

        return new FileInfo(fullName, response);
    }
    private static IFileSystemStructureLinkInfo? GetInfo(GetObjectResponse response)
    {
        if (response == null)
            return null;

        if (response.Key.EndsWith("/"))
            return new DirectoryInfo(response);

        return new FileInfo(response);
    }
    private static IFileSystemStructureLinkInfo GetInfo(S3Object response)
    {
        if (response.Key.EndsWith("/"))
            return new DirectoryInfo(response);

        return new FileInfo(response);
    }

    private string GetCorrectDirectoryFullName(string directoryFullName) => directoryFullName.TrimEnd(DirectorySeparator) + DirectorySeparator;

    public void Dispose() => _storageClient?.Dispose();

    private class FileInfo : IFileLinkInfo
    {
        public string FullName { get; }
        public bool Exists => true;
        public bool? IsDirectory => false;
        public DateTime? CreationTime { get; }
        public DateTime? LastWriteTime { get; }
        public bool IsHidden => false;
        public bool IsReadOnly => false;

        public string ContentPath => FullName;
        public FileHash Hash { get; }
        public long Length { get; }

        public FileInfo(GetObjectResponse response)
        {
            FullName = response.Key;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
            Length = response.ContentLength;
            Hash = GetHash(response.ETag);
        }
        public FileInfo(S3Object response)
        {
            FullName = response.Key;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
            Length = response.Size ?? 0;
            Hash = GetHash(response.ETag);
        }
        public FileInfo(string fullName, GetObjectMetadataResponse response)
        {
            FullName = fullName;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
            Length = response.ContentLength;
            Hash = GetHash(response.ETag);
        }

        // A multipart upload's ETag has the form "<hash>-<partCount>" and is not the MD5 of the
        // object's content, unlike a single-part upload's ETag - treat it as unknown instead of
        // mislabeling it (FileHash also strips '-' from the value, which would corrupt it further).
        private static FileHash GetHash(string? etag)
        {
            var value = etag?.Trim('"');
            return string.IsNullOrEmpty(value) || value.Contains('-')
                ? FileHash.Empty
                : new FileHash(FileHashAlgorithm.Md5, value);
        }
    }
    private class DirectoryInfo : IFileSystemStructureLinkInfo
    {
        public string FullName { get; }
        public bool Exists => true;
        public bool? IsDirectory => true;
        public DateTime? CreationTime { get; }
        public DateTime? LastWriteTime { get; }
        public bool IsHidden => false;
        public bool IsReadOnly => false;

        public DirectoryInfo(GetObjectResponse response)
        {
            FullName = response.Key;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
        }
        public DirectoryInfo(S3Object response)
        {
            FullName = response.Key;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
        }
        public DirectoryInfo(string fullName, GetObjectMetadataResponse response)
        {
            FullName = fullName;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
        }
        // Prefix-only directory (see GetLinkInfoAsync) has no marker object, so no timestamp.
        public DirectoryInfo(string fullName)
        {
            FullName = fullName;
        }
    }
}

