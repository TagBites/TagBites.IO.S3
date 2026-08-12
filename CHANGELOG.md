# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.0.0] - 2026-08-23

### Added
- File and directory move operations.
- Support for S3-compatible servers such as MinIO and Cloudflare R2.

### Changed
- Requires `TagBites.IO` 2.0.0.
- The license is Apache-2.0, previously MIT.
- Depends on `AWSSDK.S3` 4.0.100.2, previously 3.7.305.24.

### Fixed
- Reading metadata downloaded the whole object.
- The ETag of a multipart upload was exposed as an MD5 hash, which it is not.
- A batch delete reported success even when some keys failed.
- Writing with `overwrite` set to `false` replaced an existing object instead of throwing.
- A link info lookup swallowed real errors and reported the link as missing.
- The bucket root is a usable directory, so `/` can be listed and written to.

## [1.0.2] - 2024-05-24

### Changed
- Automatic versioning with MinVer.

## [1.0.1] - 2024-04-16

### Changed
- Package renamed.

## [1.0.0] - 2024-03-21

### Added
- First release. Amazon S3 and S3-compatible storage support for `TagBites.IO`, including `CreateCloudflareR2FileSystem` for Cloudflare R2, with file system name and kind.

[2.0.0]: https://github.com/TagBites/TagBites.IO.S3/compare/1.0.2...2.0.0
[1.0.2]: https://github.com/TagBites/TagBites.IO.S3/compare/1.0.1...1.0.2
[1.0.1]: https://github.com/TagBites/TagBites.IO.S3/compare/1.0.0...1.0.1
[1.0.0]: https://github.com/TagBites/TagBites.IO.S3/releases/tag/1.0.0
