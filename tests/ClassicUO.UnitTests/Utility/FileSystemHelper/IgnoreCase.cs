using System;
using System.IO;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Utility;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Utility.FileSystemHelper
{
    /// <summary>
    /// The game files come with any mix of cases. These only prove something on a case-sensitive
    /// file system, which is where the build workflow's Linux job runs them.
    /// </summary>
    public class IgnoreCase : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        public IgnoreCase()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
        }

        private void Create(string path)
        {
            string file = Path.Combine(_folder, path);

            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "x");
        }

        [Theory]
        [InlineData("Skills.idx", "Skills.idx")]
        [InlineData("skills.idx", "Skills.idx")]
        [InlineData("SKILLS.MUL", "skills.mul")]
        [InlineData("cliloc.enu", "Cliloc.enu")]
        [InlineData("music/digital/Config.txt", "Music/Digital/Config.txt")]
        [InlineData("music/digital/BRITAIN1.MP3", "Music/Digital/britain1.mp3")]
        [InlineData("Music/Digital/Britain1.mp3", "Music/Digital/britain1.mp3")]
        [InlineData("art/statics/1.art", "Art/Statics/1.art")]
        public void GameFilesAreFoundWhateverTheirCase(string onDisk, string asked)
        {
            Create(onDisk);

            using var files = new UOFileManager(ClientVersion.CV_5090, _folder);

            File.Exists(files.GetUOFilePath(asked)).Should().BeTrue();
        }

        [Fact]
        public void ListsFilesWhateverTheCaseOfTheirExtension()
        {
            Create("a.mp3");
            Create("B.MP3");
            Create("digital/c.Mp3");
            Create("d.txt");

            ClassicUO.Utility.FileSystemHelper.GetFilesIgnoreCase(_folder, "*.mp3").Should().HaveCount(2);

            ClassicUO.Utility.FileSystemHelper.GetFilesIgnoreCase(_folder, "*.mp3", recursive: true)
                .Select(Path.GetFileName).Should().BeEquivalentTo("a.mp3", "B.MP3", "c.Mp3");
        }
    }
}
