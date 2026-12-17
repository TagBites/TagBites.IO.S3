namespace TagBites.IO.S3.Utils;

internal static class PathUtils
{
    public const char DirectorySeparator = '/';
    public const string DirectorySeparatorString = "/";


    public static string ToKey(string fullName) => fullName.TrimStart(DirectorySeparator);
    public static string CombineFullName(string parentFullName, string childName) => parentFullName.TrimEnd(DirectorySeparator) + DirectorySeparator + childName;
    public static string GetCorrectDirectoryFullName(string directoryFullName)
    {
        var key = ToKey(directoryFullName).TrimEnd(DirectorySeparator);
        return key.Length == 0 ? key : key + DirectorySeparator;
    }
}
