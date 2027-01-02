using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Switcher.Tests
{
    [TestClass]
    public class AvatarTests
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "switcher-" + Guid.NewGuid().ToString("N"));

        [TestMethod]
        public async Task Picture_is_downloaded_once_and_kept_for_next_time()
        {
            var downloads = 0;
            var avatars = new Avatars(folder, _ => { downloads++; return Task.FromResult(ViewTests.Picture()); });
            Assert.IsNull(avatars.Get("octo"));
            Assert.IsTrue(await avatars.Refresh("octo"));
            Assert.IsFalse(await avatars.Refresh("octo"));
            Assert.AreEqual(1, downloads);
            Assert.IsNotNull(avatars.Get("octo"));
            Assert.IsNotNull(new Avatars(folder, _ => throw new HttpRequestException()).Get("OCTO"));
        }

        [TestMethod]
        public async Task Failed_or_damaged_download_leaves_the_letter()
        {
            var offline = new Avatars(folder, _ => throw new HttpRequestException());
            Assert.IsFalse(await offline.Refresh("octo"));
            Assert.IsNull(offline.Get("octo"));
            var damaged = new Avatars(folder, _ => Task.FromResult(new byte[] { 1, 2, 3 }));
            Assert.IsFalse(await damaged.Refresh("octo"));
            Assert.IsNull(damaged.Get("octo"));
        }

        [TestMethod]
        public async Task Damaged_file_is_ignored()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "avatar-octo.png"), "not a picture");
            var avatars = new Avatars(folder, _ => Task.FromResult(ViewTests.Picture()));
            Assert.IsNull(avatars.Get("octo"));
            Assert.IsTrue(await avatars.Refresh("octo"));
            Assert.IsNotNull(avatars.Get("octo"));
        }

        [TestMethod]
        public async Task Unsafe_name_is_never_requested()
        {
            var avatars = new Avatars(folder, _ => throw new AssertFailedException("requested"));
            Assert.IsFalse(await avatars.Refresh("../other"));
        }
    }
}
