using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System;

namespace ServerPickerX.Helpers
{
    public class ResourceHelper
    {
        private static readonly string ResourceAssemblyName =
            typeof(ResourceHelper).Assembly.GetName().Name ?? "ServerPickerPlus";

        public static Bitmap? LoadImageFromResource(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            try
            {
                return new Bitmap(AssetLoader.Open(CreateResourceUriFromPath(path)));
            }
            catch
            {
                return null;
            }
        }

        public static bool ResourceExists(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                return AssetLoader.Exists(CreateResourceUriFromPath(path));
            }
            catch
            {
                return false;
            }
        }

        public static Uri CreateResourceUriFromPath(string path)
        {
            return new Uri($"avares://{ResourceAssemblyName}/{path.TrimStart('/')}");
        }
    }
}
