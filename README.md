# TagBites.IO.S3

[![Nuget](https://img.shields.io/nuget/v/TagBites.IO.S3.svg)](https://www.nuget.org/packages/TagBites.IO.S3/)
![.NET Standard 2.1](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4)
[![License](https://img.shields.io/github/license/TagBites/TagBites.IO.S3)](https://github.com/TagBites/TagBites.IO.S3/blob/master/LICENSE.md)

Amazon S3 and S3-compatible storage (e.g. Cloudflare R2) file system support for [TagBites.IO](https://github.com/TagBites/TagBites.IO), built on `AWSSDK.S3`. Browse, read and write an S3 bucket through the same `FileSystem` API used for local disk and other storages.

## Install

```
dotnet add package TagBites.IO.S3
```

Targets `netstandard2.1`. Depends on `AWSSDK.S3`.

## Usage

```csharp
using TagBites.IO.S3;

var fs = S3FileSystem.Create(serviceUrl, accessKey, secretKey, bucketName);

var file = fs.GetFile("/reports/summary.txt");
file.WriteAllText("Hello world!");

var content = file.ReadAllText();
```

### Cloudflare R2

```csharp
using TagBites.IO.S3;

var fs = S3FileSystem.CreateCloudflareR2FileSystem(accountId, accessKey, secretKey, bucketName);
```

S3 has no real directory concept, so directories are represented as object key prefixes.

## Capabilities

- Asynchronous operations. Synchronous calls run on top of them.
- Metadata: none.
- Object storage: a directory exists only as a prefix of an object key (`FileSystemFlags.IsDirectoryAsPrefix`), so an empty directory cannot be represented.
- The ETag of a multipart upload is not an MD5 hash and is not reported as one.

## Links

- [Changelog](https://github.com/TagBites/TagBites.IO.S3/blob/master/CHANGELOG.md)
- [Security policy](https://github.com/TagBites/TagBites.IO.S3/blob/master/SECURITY.md)
- [License (MIT)](https://github.com/TagBites/TagBites.IO.S3/blob/master/LICENSE.md)
