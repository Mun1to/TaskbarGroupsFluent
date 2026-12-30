using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TaskbarGroups.Core;
using Xunit;

// What is saved is there whole, or what there was before is.
public sealed class WholeFileTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tbg-whole-").FullName;
    private string File_ => Path.Combine(_home, "data.xml");

    public void Dispose() => Directory.Delete(_home, true);

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void ItTakesThePlaceOfWhatThereWas()
    {
        WholeFile.Write(File_, Text("a longer one"));
        WholeFile.Write(File_, Text("short"));
        Assert.Equal("short", File.ReadAllText(File_));
        Assert.Single(Directory.GetFiles(_home));
    }

    [Theory]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.None)]
    public void WhatThereWasStaysIfItCannotBeSaved(FileShare share)
    {
        WholeFile.Write(File_, Text("before"));
        using (File.Open(File_, FileMode.Open, FileAccess.Read, share))
            Assert.ThrowsAny<IOException>(() => WholeFile.Write(File_, Text("after")));
        Assert.Equal("before", File.ReadAllText(File_));
        Assert.Single(Directory.GetFiles(_home));
    }

    [Fact]
    public void ItWaitsForWhoeverIsReadingIt()
    {
        WholeFile.Write(File_, Text("before"));
        FileStream reader = File.Open(File_, FileMode.Open, FileAccess.Read, FileShare.Read);
        var letGo = Task.Run(() => { Thread.Sleep(50); reader.Dispose(); });
        WholeFile.Write(File_, Text("after"));
        letGo.Wait();
        Assert.Equal("after", File.ReadAllText(File_));
    }

    [Fact]
    public async Task SeveralAtOnceLeaveOneOfThemWhole()
    {
        string[] all = Enumerable.Range(0, 6).Select(i => new string((char)('a' + i), 20_000 + i)).ToArray();
        await Task.WhenAll(all.Select(text => Task.Run(() => WholeFile.Write(File_, Text(text)))));
        Assert.Contains(File.ReadAllText(File_), all);
        Assert.Single(Directory.GetFiles(_home));
    }

    [Fact] // Read, changed and saved with nobody else saving in between.
    public async Task NobodySavesWhileItIsHeld()
    {
        WholeFile.Write(File_, Text("1"));
        Task other = Task.CompletedTask;
        using (WholeFile.Hold(File_))
        {
            other = Task.Run(() => WholeFile.Write(File_, Text("other")));
            Thread.Sleep(150);
            Assert.Equal("1", File.ReadAllText(File_));
            WholeFile.Write(File_, Text("2"));
            Assert.Equal("2", File.ReadAllText(File_));
        }
        await other;
        Assert.Equal("other", File.ReadAllText(File_));
    }
}
