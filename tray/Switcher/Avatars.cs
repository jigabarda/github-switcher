using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Switcher
{
    /// <summary>
    /// Public GitHub profile pictures, kept on this computer so the icon does not wait for the network.
    /// Anything that goes wrong leaves the account with its letter.
    /// </summary>
    internal sealed class Avatars
    {
        private const int Size = 96;
        private static readonly HttpClient Http = CreateClient();
        private readonly Dictionary<string, byte[]> pictures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> tried = new(StringComparer.OrdinalIgnoreCase);
        private readonly string folder;
        private readonly Func<string, Task<byte[]>> download;

        public Avatars(string folder, Func<string, Task<byte[]>>? download = null)
        {
            this.folder = folder;
            this.download = download ?? Download;
        }

        /// <summary>The picture as a small PNG, or null when there is none yet.</summary>
        public byte[]? Get(string login)
        {
            if (pictures.TryGetValue(login, out var picture))
            {
                return picture;
            }
            try
            {
                return File.Exists(FileFor(login)) ? pictures[login] = Clean(File.ReadAllBytes(FileFor(login))) : null;
            }
            catch (Exception)
            {
                return null; // Unreadable or damaged. The next download replaces it.
            }
        }

        /// <summary>Downloads the picture at most once a day, or once an hour after a failure. True when it changed.</summary>
        public async Task<bool> Refresh(string login)
        {
            if (!AccountService.IsLogin(login) || tried.TryGetValue(login, out var next) && DateTime.UtcNow < next)
            {
                return false;
            }
            tried[login] = DateTime.UtcNow.AddHours(1);
            try
            {
                var fresh = Clean(await download(login));
                tried[login] = DateTime.UtcNow.AddDays(1);
                var old = Get(login);
                if (old != null && Convert.ToBase64String(old) == Convert.ToBase64String(fresh))
                {
                    return false;
                }
                pictures[login] = fresh;
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(FileFor(login), fresh);
                return true;
            }
            catch (Exception)
            {
                return pictures.ContainsKey(login);
            }
        }

        // The prefix avoids names Windows reserves, such as "con".
        private string FileFor(string login) => Path.Combine(folder, "avatar-" + login.ToLowerInvariant() + ".png");

        // Decodes and redraws the picture, so only pixels are kept from what was downloaded.
        private static byte[] Clean(byte[] data)
        {
            using var input = new MemoryStream(data);
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.DecodePixelWidth = Size;
            source.DecodePixelHeight = Size;
            source.StreamSource = input;
            source.EndInit();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0)));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GitHubAccountSwitcher");
            return client;
        }

        private static async Task<byte[]> Download(string login)
        {
            using var response = await Http.GetAsync($"https://github.com/{login}.png?size={Size}");
            response.EnsureSuccessStatusCode();
            var from = response.RequestMessage.RequestUri;
            if (from.Scheme != Uri.UriSchemeHttps || !from.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The picture did not come from GitHub.");
            }
            return await response.Content.ReadAsByteArrayAsync();
        }
    }
}
