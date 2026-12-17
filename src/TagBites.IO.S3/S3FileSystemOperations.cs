using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using TagBites.IO.Operations;
using TagBites.IO.S3.Utils;

namespace TagBites.IO.S3;

internal class S3FileSystemOperations : IFileSystemAsyncWriteOperations, IFileSystemFeatureSupport, IDisposable
{
    internal const string HttpsSchemePrefix = "https://";

    private readonly string _bucketName;
    private readonly IAmazonS3 _storageClient;
    private readonly bool _disablePayloadSigning;

    public string Kind => "s3";
    public string Name => _bucketName;

    FileSystemOperationsFeatures IFileSystemFeatureSupport.Features => FileSystemOperationsFeatures.ConcurrentWriteOperations | FileSystemOperationsFeatures.RootedPaths;

    public S3FileSystemOperations(string serviceUrl, string accessKey, string secretKey, string bucketName)
    {
        var credentials = new BasicAWSCredentials(accessKey, secretKey);
        _storageClient = new AmazonS3Client(credentials, new AmazonS3Config
        {
            ServiceURL = serviceUrl,
            // Self-hosted S3-compatible servers only accept path-style addressing.
            ForcePathStyle = true,
        });

        _bucketName = bucketName ?? throw new ArgumentNullException(nameof(bucketName));
        // AWS4Signer rejects DisablePayloadSigning over plain HTTP.
        _disablePayloadSigning = serviceUrl.StartsWith(HttpsSchemePrefix, StringComparison.OrdinalIgnoreCase);
    }


    public async Task<IFileSystemStructureLinkInfo?> GetLinkInfoAsync(string fullName)
    {
        if (PathUtils.ToKey(fullName).Length == 0)
            return new DirectoryInfo(fullName);

        try
        {
            return await GetLinkInfoCoreAsync(fullName);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            var directoryFullName = PathUtils.GetCorrectDirectoryFullName(fullName);
            var listResponse = await _storageClient.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = _bucketName,
                Prefix = directoryFullName,
                MaxKeys = 1
            });

            if (listResponse.S3Objects is not [var first, ..])
                return null;

            return first.Key == directoryFullName
                ? new DirectoryInfo(fullName, first)
                : new DirectoryInfo(fullName);
        }
    }
    private async Task<IFileSystemStructureLinkInfo?> GetLinkInfoCoreAsync(string fullName)
    {
        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, PathUtils.ToKey(fullName));
        return GetInfo(fullName, response);
    }

    public async Task ReadFileAsync(FileLink file, Stream stream)
    {
        var response = await _storageClient.GetObjectAsync(_bucketName, PathUtils.ToKey(file.FullName));
        await using var responseStream = response.ResponseStream;
        await responseStream.CopyToAsync(stream);
        stream.Seek(0, SeekOrigin.Begin);
    }
    public async Task<IFileLinkInfo> WriteFileAsync(FileLink file, Stream stream, bool overwrite)
    {
        if (!overwrite && await FileExistsAsync(PathUtils.ToKey(file.FullName)))
            throw new IOException($"Unable to create a new file. File already exists: {file.FullName}");

        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = PathUtils.ToKey(file.FullName),
            InputStream = stream,
            DisablePayloadSigning = _disablePayloadSigning
        };
        await _storageClient.PutObjectAsync(request);

        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, PathUtils.ToKey(file.FullName));
        return new FileInfo(file.FullName, response);
    }
    public async Task<IFileLinkInfo> MoveFileAsync(FileLink source, FileLink destination, bool overwrite)
    {
        if (!overwrite && await FileExistsAsync(PathUtils.ToKey(destination.FullName)))
            throw new IOException($"Unable to move a new file. File already exists: {destination.FullName}");

        await _storageClient.CopyObjectAsync(_bucketName, PathUtils.ToKey(source.FullName), _bucketName, PathUtils.ToKey(destination.FullName));
        await _storageClient.DeleteObjectAsync(_bucketName, PathUtils.ToKey(source.FullName));

        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, PathUtils.ToKey(destination.FullName));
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
    public async Task DeleteFileAsync(FileLink file) => await _storageClient.DeleteObjectAsync(_bucketName, PathUtils.ToKey(file.FullName));

    public async Task<IFileSystemStructureLinkInfo> CreateDirectoryAsync(DirectoryLink directory)
    {
        var directoryFullName = PathUtils.GetCorrectDirectoryFullName(directory.FullName);
        if (directoryFullName.Length == 0)
            return new DirectoryInfo(directory.FullName);

        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = directoryFullName,
            InputStream = new MemoryStream([]),
            DisablePayloadSigning = _disablePayloadSigning
        };

        await _storageClient.PutObjectAsync(request);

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
        var sourceFullName = PathUtils.GetCorrectDirectoryFullName(source.FullName);
        var destinationFullName = PathUtils.GetCorrectDirectoryFullName(destination.FullName);

        var hasMarkerObject = false;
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

            foreach (var s3Object in listResponse.S3Objects ?? [])
            {
                hasMarkerObject |= s3Object.Key == sourceFullName;
                var destinationKey = destinationFullName + s3Object.Key[sourceFullName.Length..];
                await _storageClient.CopyObjectAsync(_bucketName, s3Object.Key, _bucketName, destinationKey);
                await _storageClient.DeleteObjectAsync(_bucketName, s3Object.Key);
            }

            continuationToken = listResponse.NextContinuationToken;
            isTruncated = listResponse.IsTruncated ?? false;
        }

        if (!hasMarkerObject)
            return new DirectoryInfo(destination.FullName);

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
        var directoryFullName = PathUtils.GetCorrectDirectoryFullName(directory.FullName);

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

                if (response.S3Objects is { Count: > 0 })
                {
                    var deleteRequest = new DeleteObjectsRequest
                    {
                        BucketName = _bucketName,
                        Objects = response.S3Objects.Select(x => new KeyVersion { Key = x.Key }).ToList()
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

            if (response.S3Objects?.Any(x => x.Key != directoryFullName) == true)
                throw new IOException("Folder is not empty.");

            await _storageClient.DeleteObjectAsync(_bucketName, directoryFullName);
        }
    }

    public async Task<IList<IFileSystemStructureLinkInfo>> GetLinksAsync(DirectoryLink directory, FileSystem.ListingOptions options)
    {
        var directoryFullName = PathUtils.GetCorrectDirectoryFullName(directory.FullName);
        options.RecursiveHandled = true;

        var isTruncated = true;
        string? continuationToken = null;
        var result = new List<IFileSystemStructureLinkInfo>();
        var directoryKeys = new HashSet<string>();

        var delimiter = !options.Recursive ? PathUtils.DirectorySeparatorString : null;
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

            // Some S3-compatible servers like MinIO return null instead of an empty list.
            if (response.S3Objects is { Count: > 0 })
            {
                foreach (var item in response.S3Objects.Where(x => x.Key != directoryFullName))
                {
                    AddParentDirectories(item.Key);

                    if (!item.Key.EndsWith(PathUtils.DirectorySeparatorString, StringComparison.Ordinal) || directoryKeys.Add(item.Key))
                        result.Add(GetInfo(GetFullName(item.Key), item));
                }
            }

            if (options is { Recursive: false, SearchForDirectories: true } && response.CommonPrefixes is { Count: > 0 })
            {
                foreach (var prefix in response.CommonPrefixes)
                {
                    var link = await GetLinkInfoAsync(GetFullName(prefix));
                    if (link != null)
                        result.Add(link);
                }
            }

            continuationToken = response.NextContinuationToken;
            isTruncated = response.IsTruncated ?? false;
        }

        return result;

        void AddParentDirectories(string key)
        {
            for (var index = directoryFullName.Length; (index = key.IndexOf(PathUtils.DirectorySeparator, index)) >= 0 && index < key.Length - 1; index++)
                if (options.SearchForDirectories && directoryKeys.Add(key[..(index + 1)]))
                    result.Add(new DirectoryInfo(GetFullName(key[..(index + 1)])));
        }
        string GetFullName(string key) => PathUtils.CombineFullName(directory.FullName, key[directoryFullName.Length..]);
    }
    public async Task<IFileSystemStructureLinkInfo> UpdateMetadataAsync(FileSystemStructureLink link, IFileSystemLinkMetadata metadata)
    {
        var response = await _storageClient.GetObjectMetadataAsync(_bucketName, PathUtils.ToKey(link.FullName));
        return GetInfo(link.FullName, response)!;
    }

    private static IFileSystemStructureLinkInfo? GetInfo(string fullName, GetObjectMetadataResponse? response)
    {
        if (response == null)
            return null;

        if (fullName.EndsWith(PathUtils.DirectorySeparatorString, StringComparison.Ordinal))
            return new DirectoryInfo(fullName, response);

        return new FileInfo(fullName, response);
    }
    private static IFileSystemStructureLinkInfo GetInfo(string fullName, S3Object response)
    {
        if (response.Key.EndsWith(PathUtils.DirectorySeparatorString, StringComparison.Ordinal))
            return new DirectoryInfo(fullName, response);

        return new FileInfo(fullName, response);
    }
    private static DateTime? GetLastModified(S3Object response) =>
        response.LastModified is { } value
            ? new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Kind)
            : null;

    public void Dispose() => _storageClient.Dispose();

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

        public FileInfo(string fullName, S3Object response)
        {
            FullName = fullName;
            CreationTime = GetLastModified(response);
            LastWriteTime = CreationTime;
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

        // A multipart upload's ETag is "<hash>-<partCount>", not the content MD5, and FileHash would strip the '-'.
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

        public DirectoryInfo(string fullName, S3Object response)
        {
            FullName = fullName;
            CreationTime = GetLastModified(response);
            LastWriteTime = CreationTime;
        }
        public DirectoryInfo(string fullName, GetObjectMetadataResponse response)
        {
            FullName = fullName;
            CreationTime = response.LastModified;
            LastWriteTime = response.LastModified;
        }
        public DirectoryInfo(string fullName)
        {
            FullName = fullName;
        }
    }
}

