using System;
using System.IO;
using Windows.ApplicationModel;

namespace directory_copy;

internal static class AppAssets
{
    public static string GetAssetPath(string fileName)
    {
        var outputPath = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        if (File.Exists(outputPath))
        {
            return outputPath;
        }

        try
        {
            var packagePath = Path.Combine(Package.Current.InstalledLocation.Path, "Assets", fileName);
            if (File.Exists(packagePath))
            {
                return packagePath;
            }
        }
        catch
        {
            // Unpackaged runs do not always have Package.Current available.
        }

        return outputPath;
    }
}
