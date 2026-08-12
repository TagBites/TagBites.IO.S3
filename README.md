# TagBites.IO.S3

[![Nuget](https://img.shields.io/nuget/v/TagBites.IO.S3.svg)](https://www.nuget.org/packages/TagBites.IO.S3/)
![.NET Standard 2.1](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4)
[![License](https://img.shields.io/github/license/TagBites/TagBites.IO.S3)](https://github.com/TagBites/TagBites.IO.S3/blob/master/LICENSE.md)
[![Downloads](https://img.shields.io/nuget/dt/TagBites.IO.S3.svg)](https://www.nuget.org/packages/TagBites.IO.S3/)

Amazon S3 and S3-compatible storage (e.g. Cloudflare R2) file system support for [TagBites.IO](https://github.com/TagBites/TagBites.IO), built on `AWSSDK.S3`. Browse, read and write an S3 bucket through the same `FileSystem` API used for local disk and other storages.

## Install

```
dotnet add package TagBites.IO.S3
```

Targets `netstandard2.1`. Depends on `AWSSDK.S3`.

## Usage

```csharp
using var fs = S3FileSystem.Create(serviceUrl, accessKey, secretKey, bucketName);

var file = fs.GetFile("/reports/summary.txt");
file.WriteAllText("Hello world!");

var content = file.ReadAllText(); // "Hello world!"
```

Connection options, capabilities and limits: [documentation](https://tagbites.com/io/file-systems/s3).

## Links

- [Changelog](https://tagbites.com/io/changelog#s3)
