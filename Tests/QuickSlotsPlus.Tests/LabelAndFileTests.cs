using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class LabelTextTests
    {
        [Theory]
        [InlineData("Alpha6", "6")]
        [InlineData("Alpha0", "0")]
        [InlineData("Minus", "-")]
        [InlineData("Equals", "=")]
        [InlineData("Keypad7", "7")]
        [InlineData("F5", "F5")]
        [InlineData("Mouse4", "Mouse4")]
        public void DefaultLabels(string key, string expected)
        {
            Assert.Equal(expected, LabelText.KeyCodeToString(key, null));
        }

        [Fact]
        public void CustomLabelOverridesDefault()
        {
            var custom = new Dictionary<string, string> { ["Alpha6"] = "Six", ["F5"] = "R" };
            Assert.Equal("Six", LabelText.KeyCodeToString("Alpha6", custom));
            Assert.Equal("R", LabelText.KeyCodeToString("F5", custom));
            Assert.Equal("7", LabelText.KeyCodeToString("Alpha7", custom));
        }

        [Fact]
        public void NullKeyGivesEmptyLabel()
        {
            Assert.Equal("", LabelText.KeyCodeToString(null, null));
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{}")]
        public void CustomLabelsNeverNull(string json)
        {
            Assert.NotNull(LabelText.ParseCustomLabels(json));
        }

        [Fact]
        public void MalformedCustomLabelsThrowJsonException()
        {
            Assert.ThrowsAny<JsonException>(() => LabelText.ParseCustomLabels("{ \"Alpha6\": "));
        }
    }

    public sealed class CachedJsonFileTests : IDisposable
    {
        private readonly string dir = Path.Combine(Path.GetTempPath(), "QuickSlotsPlusTests", Guid.NewGuid().ToString("N"));
        private readonly string path;
        private readonly List<Exception> errors = new();

        public CachedJsonFileTests()
        {
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "allowItems.json");
        }

        public void Dispose()
        {
            Directory.Delete(dir, true);
        }

        private CachedJsonFile<Dictionary<string, int>> NewFile() =>
            new(path, AllowItems.Parse, () => new Dictionary<string, int>(), errors.Add);

        private void Write(string text, int secondsFromNow)
        {
            File.WriteAllText(path, text);
            // Timestamps can be coarse; move them so each write counts as a change.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(secondsFromNow));
        }

        [Fact]
        public void MissingFileGivesEmptyAndNoError()
        {
            var file = NewFile();
            Assert.Empty(file.Get());
            Assert.Empty(errors);
            Assert.Equal(0, file.ReadCount);
        }

        [Fact]
        public void ReadsOnceUntilTheFileChanges()
        {
            Write("{ \"Knife\": 1 }", 1);
            var file = NewFile();
            for (int i = 0; i < 100; i++)
            {
                Assert.Equal(1, file.Get()["Knife"]);
            }
            Assert.Equal(1, file.ReadCount);

            Write("{ \"Knife\": 2 }", 2);
            Assert.Equal(2, file.Get()["Knife"]);
            Assert.Equal(2, file.ReadCount);
        }

        [Fact]
        public void DeletingTheFileClearsTheValue()
        {
            // The old loader kept the last reservations after allowItems.json was deleted.
            Write("{ \"Knife\": 1 }", 1);
            var file = NewFile();
            Assert.Single(file.Get());

            File.Delete(path);
            Assert.Empty(file.Get());
        }

        [Fact]
        public void MalformedFileReportsOncePerVersion()
        {
            // The old loader showed the error on screen three times for every item picked up.
            Write("{ \"Knife\": ", 1);
            var file = NewFile();
            for (int i = 0; i < 10; i++)
            {
                Assert.Empty(file.Get());
            }
            Assert.Single(errors);
            Assert.IsAssignableFrom<JsonException>(errors[0]);

            Write("{ \"Knife\": 3 }", 2);
            Assert.Equal(3, file.Get()["Knife"]);
            Assert.Single(errors);
        }

        [Fact]
        public void EmptyFileGivesEmptyNotNull()
        {
            Write("", 1);
            Assert.Empty(NewFile().Get());
            Assert.Empty(errors);
        }

        [Fact]
        public void InvalidateForcesARead()
        {
            Write("{ \"Knife\": 1 }", 1);
            var file = NewFile();
            file.Get();
            file.Invalidate();
            file.Get();
            Assert.Equal(2, file.ReadCount);
        }
    }
}
