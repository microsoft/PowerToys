// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;

namespace Microsoft.PowerToys.ThumbnailHandler.Gcode
{
    internal static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        public static int Main(string[] args)
        {
            if (args == null || args.Length != 2)
            {
                int argCount = args?.Length ?? 0;
                Console.Error.WriteLine("Gcode thumbnail - wrong number of args: " + argCount.ToString(CultureInfo.InvariantCulture));
                return 1;
            }

            string filePath = args[0];
            if (!uint.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint cx))
            {
                Console.Error.WriteLine("Gcode thumbnail - invalid size arg: " + args[1]);
                return 1;
            }

            var thumbnailProvider = new GcodeThumbnailProvider(filePath);
            using Bitmap? thumbnail = thumbnailProvider.GetThumbnail(cx);
            if (thumbnail != null)
            {
                filePath = filePath.Replace(".gcode", ".bmp");
                thumbnail.Save(filePath, ImageFormat.Bmp);
            }

            return 0;
        }
    }
}
