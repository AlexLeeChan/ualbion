using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api.Settings;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Flic;
using UAlbion.Formats.Assets.HdVideo;
using UAlbion.Formats.Assets.Smacker;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Tests;
using UAlbion.Game.Veldrid.Assets;
using Xunit;

namespace UAlbion.Tests;

/// <summary>HD pictures instead of those of films and animations. All of them are made up, each has one colour that tells its number</summary>
[Collection(GameDataCollection.Name)]
public sealed class HdVideoTests : IDisposable
{
    static readonly PictureDecoder Decoder = new();
    static readonly byte[] SomeDigest = SHA256.HashData("made up"u8);
    static readonly VideoId Intro = new(AssetType.Video, 101); // Base.Video.Intro. So these tests need no game
    readonly List<HeadlessGame> _games = [];

    public void Dispose()
    {
        HeadlessGame.Mods = ["Albion"];
        HeadlessGame.Settings = null;
        foreach (var game in _games)
        {
            game.Exchange.Raise(new SkipFilmEvent(), null);
            game.Exchange.Raise(new UAlbion.Formats.ScriptEvents.ShowMapEvent(), null);
        }

        if (GameDataFactAttribute.BasePath == null)
            return;

        // Whoever reads ahead lets go of the file a moment later, and has to
        for (int i = 0; Directory.Exists(MadeUpFolder); i++)
        {
            try { Directory.Delete(MadeUpFolder, true); }
            catch (IOException) when (i < 200) { Thread.Sleep(10); }
        }
    }

    static byte Grey(int picture) => (byte)(20 + picture * 11 % 200);
    static byte[] Jpeg(int width, int height, byte grey)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(grey, grey, grey));
        using var stream = new MemoryStream();
        image.Save(stream, new JpegEncoder { Quality = 100, ColorType = JpegEncodingColor.YCbCrRatio444 });
        return stream.ToArray();
    }

    /// <summary>A whole .hdv. What is wrong with it is done afterwards, or with the pictures</summary>
    static byte[] Build(int id, int width, int height, int count, byte[] digest, int scale = 4, Func<int, byte[]> picture = null)
    {
        var pictures = Enumerable.Range(0, count).Select(i => picture?.Invoke(i) ?? Jpeg(width * scale, height * scale, Grey(i))).ToList();
        using var table = new MemoryStream();
        using (var w = new BinaryWriter(table, Encoding.ASCII, true))
        {
            long offset = 56 + 16 * count;
            foreach (var x in pictures)
            {
                w.Write(offset); w.Write(x.Length); w.Write(Crc32.Of(x));
                offset += x.Length;
            }
        }

        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write("AHDV"u8); w.Write((ushort)1); w.Write((ushort)id);
            foreach (int x in new[] { width * scale, height * scale, width, height }) w.Write((ushort)x);
            w.Write(count); w.Write(digest); w.Write(Crc32.Of(table.ToArray())); w.Write(table.ToArray());
            foreach (var x in pictures) w.Write(x);
        }

        return stream.ToArray();
    }

    // ------------------------------------------------------------------------------------------------------------------------- The file

    [Fact]
    public void ChecksumIsTheOneOfZip() => Assert.Equal(0xCBF43926, Crc32.Of("123456789"u8));

    [Fact]
    public void FileGivesItsPictures()
    {
        var bytes = Build(7, 8, 6, 3, SomeDigest);
        using var file = new HdVideoFile(new MemoryStream(bytes));
        Assert.Equal((7, 32, 24, 8, 6, 4, 3), (file.Id, file.Width, file.Height, file.OriginalWidth, file.OriginalHeight, file.Scale, file.Count));
        Assert.Equal(SomeDigest, file.Digest);
        byte[] buffer = null;
        var points = new uint[32 * 24];
        foreach (int i in new[] { 2, 0, 1 })
        {
            int length = file.Read(i, ref buffer);
            Decoder.DecodeJpeg(buffer, length, 32, 24, points);
            Assert.All(points, x => Assert.InRange((int)(x & 0xff), Grey(i) - 1, Grey(i) + 1));
            Assert.All(points, x => Assert.Equal(0xffu, x >> 24));
        }
    }

    [Theory]
    [InlineData("another kind", "no HD film")]
    [InlineData("another version", "version")]
    [InlineData("another shape", "does not fit")]
    [InlineData("no pictures", "pictures")]
    [InlineData("very many pictures", "pictures")]
    [InlineData("the list", "list")]
    [InlineData("the end is missing", "too short")]
    [InlineData("half of the list", "too short")]
    [InlineData("nothing at all", "too short")]
    public void DamagedFileIsRefused(string damage, string reason)
    {
        var bytes = Build(7, 8, 6, 3, SomeDigest);
        switch (damage)
        {
            case "another kind": bytes[0]++; break;
            case "another version": bytes[4]++; break;
            case "another shape": bytes[8]++; break;
            case "no pictures": bytes[16] = 0; break;
            case "very many pictures": bytes[19] = 0x7f; break;
            case "the list": bytes[60]++; break;
            case "the end is missing": bytes = bytes[..^1]; break;
            case "half of the list": bytes = bytes[..70]; break;
            case "nothing at all": bytes = []; break;
        }

        var stream = new MemoryStream(bytes);
        Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => new HdVideoFile(stream)).Message, StringComparison.Ordinal);
        Assert.False(stream.CanRead); // Closed
    }

    [Fact]
    public void AnotherSizeOfAPictureIsRefused()
    {
        var jpeg = Jpeg(16, 8, 100);
        Assert.Throws<InvalidDataException>(() => Decoder.DecodeJpeg(jpeg, jpeg.Length, 8, 16, new uint[128]));
    }

    // ------------------------------------------------------------------------------------------------------------------------- Holes

    /// <summary>Where the original has nothing there is nothing. In the middle of a point everything is as there, and the edge between them is soft</summary>
    [Fact]
    public void HolesStayHoles()
    {
        const int width = 6, height = 5, scale = 4;
        byte[] original =
        [
            1, 1, 1, 1, 1, 1,
            1, 0, 0, 1, 1, 1,
            1, 0, 0, 1, 1, 1,
            1, 1, 1, 1, 0, 0,
            1, 1, 1, 1, 0, 0
        ];
        var target = Enumerable.Repeat(0xff808080, width * height * scale * scale).ToArray();
        HdVideo.CutHoles(original, width, height, scale, target);
        uint alpha(int x, int y) => target[y * width * scale + x] >> 24;
        Assert.Equal(0u, alpha(8, 8)); // The middle of the hole
        Assert.Equal(0u, alpha(23, 19)); // It goes on beyond the edge
        Assert.Equal(255u, alpha(0, 0));
        Assert.Equal(255u, alpha(14, 6));
        Assert.InRange(alpha(3, 8), 128u, 254u);
        Assert.InRange(alpha(4, 8), 1u, 127u);
        double share = target.Average(x => (x >> 24) / 255.0);
        Assert.Equal(original.Count(x => x != 0) / (double)original.Length, share, 0.02); // Neither more nor less of it
        Assert.All(target, x => Assert.Equal(0x808080u, x & 0xffffff));
    }

    [Fact]
    public void WithoutHolesNothingIsCut()
    {
        var target = Enumerable.Repeat(0xff808080, 64).ToArray();
        HdVideo.CutHoles([1, 2, 3, 4], 2, 2, 4, target);
        Assert.All(target, x => Assert.Equal(0xff808080, x));
    }

    // ------------------------------------------------------------------------------------------------------------------------- Ahead of the game

    /// <summary>Each picture waits for its permission</summary>
    sealed class SlowDecoder : IPictureDecoder
    {
        public SemaphoreSlim Permission { get; } = new(0);
        public int Done;
        public void DecodeJpeg(byte[] jpeg, int length, int width, int height, Span<uint> target)
        {
            Permission.Wait();
            Decoder.DecodeJpeg(jpeg, length, width, height, target);
            Interlocked.Increment(ref Done);
        }
    }

    static MockModApplier Mods(byte[] file) => new() { HdVideo = (_, digest) => digest.SequenceEqual(SomeDigest) ? new HdVideoFile(new MemoryStream(file)) : null };
    static HdVideo Open(MockModApplier mods, int count, bool isEndless = false, IPictureDecoder decoder = null, Func<long> clock = null) => HdVideo.Open(mods, decoder ?? Decoder, Intro, SomeDigest, 8, 8, count, isEndless, clock);
    static int Shown(HdVideo hd) => (int)(hd.Texture.PixelData[0] & 0xff);
    static readonly TimeSpan Long = TimeSpan.FromSeconds(20);

    static void WaitFor(Func<bool> what)
    {
        for (int i = 0; i < 2000 && !what(); i++) Thread.Sleep(5);
        Assert.True(what());
    }

    /// <summary>However slow the PC is: the game doesn't wait, an old picture stays only for a moment, and then the original comes</summary>
    [Fact]
    public void TheGameNeverWaitsForASlowOne()
    {
        var slow = new SlowDecoder();
        var mods = Mods(Build(Intro.Id, 8, 8, 30, SomeDigest));
        long time = 0;
        using var hd = Open(mods, 30, decoder: slow, clock: () => time);
        Assert.False(hd.Show(0, default)); // Nothing is there, so that of the original
        slow.Permission.Release();
        WaitFor(() => hd.Show(0, default));
        Assert.InRange(Shown(hd), Grey(0) - 1, Grey(0) + 1);
        foreach (int i in new[] { 1, 9 }) // Also when the PC was busy, and many are left out at once
        {
            time += 100;
            Assert.True(hd.Show(i, default));
            Assert.InRange(Shown(hd), Grey(0) - 1, Grey(0) + 1); // Still the first one
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        time += 100;
        for (int i = 10; i < 24; i++)
            Assert.False(hd.Show(i, default));
        Assert.True(clock.ElapsedMilliseconds < 500, $"{clock.ElapsedMilliseconds} ms");

        slow.Permission.Release(100);
        WaitFor(() => hd.Show(24, default)); // There it is again, and the right one
        Assert.InRange(Shown(hd), Grey(24) - 1, Grey(24) + 1);
        Assert.Empty(mods.Faults);
    }

    [Fact]
    public void AheadIsOnlyAFew()
    {
        var slow = new SlowDecoder();
        slow.Permission.Release(1000);
        using var hd = Open(Mods(Build(Intro.Id, 8, 8, 30, SomeDigest)), 30, decoder: slow);
        Assert.True(hd.Show(0, default, Long));
        WaitFor(() => Volatile.Read(ref slow.Done) == 4);
        Thread.Sleep(100);
        Assert.Equal(4, Volatile.Read(ref slow.Done));
        Assert.True(hd.Show(1, default)); // Was ready
        Assert.InRange(Shown(hd), Grey(1) - 1, Grey(1) + 1);
        WaitFor(() => Volatile.Read(ref slow.Done) == 5);
    }

    [Fact]
    public void BehindTheLastOneComesTheFirst()
    {
        using var hd = Open(Mods(Build(Intro.Id, 8, 8, 6, SomeDigest)), 6, true);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(hd.Show(i % 6, default, Long));
            Assert.InRange(Shown(hd), Grey(i % 6) - 1, Grey(i % 6) + 1);
        }
    }

    /// <summary>One that has fewer pictures than places for them</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void VeryShortOnesWork(int count)
    {
        foreach (bool isEndless in new[] { false, true })
        {
            using var hd = Open(Mods(Build(Intro.Id, 8, 8, count, SomeDigest)), count, isEndless);
            for (int i = 0; i < (isEndless ? 10 : count); i++)
                Assert.True(hd.Show(i % count, default, Long));
        }
    }

    /// <summary>One damaged picture ends it, with one message</summary>
    [Theory]
    [InlineData("its bytes")]
    [InlineData("no JPEG")]
    [InlineData("another size")]
    public void FromADamagedPictureOnTheOriginalIsShown(string damage)
    {
        var file = Build(Intro.Id, 8, 8, 10, SomeDigest, picture: i => i != 5 ? null : damage switch { "no JPEG" => new byte[500], "another size" => Jpeg(40, 32, 9), _ => null });
        if (damage == "its bytes")
            file[BitConverter.ToInt32(file, 56 + 16 * 5) + 30]++;

        var mods = Mods(file);
        using var hd = Open(mods, 10);
        Assert.True(hd.Show(0, default, Long));
        Assert.True(hd.Show(1, default, Long));
        WaitFor(() => !hd.Show(4, default));
        for (int i = 5; i < 10; i++)
            Assert.False(hd.Show(i, default, Long));
        Assert.Contains("picture 5", Assert.Single(mods.Faults), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(8, 8, 9)]
    [InlineData(8, 8, 11)]
    [InlineData(8, 12, 10)]
    public void OneThatDoesNotFitIsNotShown(int width, int height, int count)
    {
        var mods = Mods(Build(Intro.Id, width, height, count, SomeDigest));
        Assert.Null(Open(mods, 10));
        Assert.Contains($"{count} pictures", Assert.Single(mods.Faults), StringComparison.Ordinal);
    }

    [Fact]
    public void ThatOfAnotherEditionIsNoFault()
    {
        var mods = Mods(Build(Intro.Id, 8, 8, 10, SomeDigest));
        Assert.Null(HdVideo.Open(mods, Decoder, Intro, new byte[32], 8, 8, 10, false));
        Assert.Null(HdVideo.Open(mods, null, Intro, SomeDigest, 8, 8, 10, false));
        Assert.Empty(mods.Faults);
    }

    // ------------------------------------------------------------------------------------------------------------------------- In the game

    const string MadeUp = "_HdVideoTest"; // Nothing with such a name gets into the repository
    static string MadeUpFolder => Path.Combine(GameDataFactAttribute.BasePath, "mods", MadeUp);

    /// <param name="files">Of a number, under any name</param>
    static void BuildMod(params (int Id, string Name, byte[] Bytes)[] files)
    {
        Directory.CreateDirectory(Path.Combine(MadeUpFolder, "Assets"));
        File.WriteAllText(Path.Combine(MadeUpFolder, "modinfo.json"), """{ "Name": "Made up", "Description": "", "Author": "", "Version": "0.1.0", "IsHd": true, "Dependencies": [ "Albion" ], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }""");
        File.WriteAllText(Path.Combine(MadeUpFolder, "assets.json"), "{" + string.Join(",", files.GroupBy(x => x.Id).Select(g =>
            $"\"vid.{g.Key}\": {{ \"Files\": {{ {string.Join(",", g.Select(x => $"\"Assets/{x.Name}.hdv\": {{}}"))} }} }}")) + "}");
        foreach (var (_, name, bytes) in files)
            if (bytes != null)
                File.WriteAllBytes(Path.Combine(MadeUpFolder, "Assets", name + ".hdv"), bytes);
    }

    (HeadlessGame Game, SoundTestGame.FakeOutput Sound) Start(bool isHd = true, PictureDecoder decoder = null, List<string> log = null)
    {
        HeadlessGame.Mods = ["Albion", MadeUp];
        HeadlessGame.Settings = new TestSettings { Text = $"{{ \"ConfigVersion\": 1, \"User.Gameplay.HdGraphics\": {(isHd ? "true" : "false")} }}" };
        var result = SoundTestGame.Start("Map.TorontoBegin 31 76");
        _games.Add(result.Item1);
        result.Item1.Exchange.Attach(new HdGraphics());
        if (log != null) result.Item1.Exchange.Attach(new LogListener(log));
        result.Item1.Exchange.Attach(decoder ?? new PictureDecoder());
        result.Item1.Run(0.1f);
        Assert.Equal(isHd, result.Item1.Exchange.Resolve<IModApplier>().IsHd);
        return result;
    }

    static FlicFile Original(int id) => HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadVideo(new VideoId(AssetType.Video, id));
    static byte[] BuildFor(int id, FlicFile flic, int scale = 1, Func<int, byte[]> picture = null) => Build(id, flic.Width, flic.Height, flic.Play().FrameCount, flic.Digest, scale, picture);
    /// <summary>A picture of the game for which no time passes</summary>
    static void Still(HeadlessGame game)
    {
        game.Exchange.Raise(Api.Eventing.BeginFrameEvent.Instance, null);
        game.Exchange.Raise(new EngineUpdateEvent(0), null);
        game.Exchange.FlushQueuedEvents();
    }

    static void Toggle(HeadlessGame game) => game.Exchange.Raise(new ToggleHdGraphicsEvent(), null);

    static FlicAnimation Begin(HeadlessGame game, string start)
    {
        game.Exchange.Raise(Api.Eventing.Event.Parse(start, out _), null);
        return ConversationPlayer.Descendants((VideoManager)game.Exchange.Resolve<IVideoManager>()).OfType<FlicAnimation>().Last();
    }

    static List<(string Name, int Width, int First)> Pictures(HeadlessGame game) => game.Exchange.AllSubscribers.OfType<UAlbion.Core.Visual.Sprite>().Distinct()
        .Where(x => x.Texture?.Name?.StartsWith("V:", StringComparison.Ordinal) == true).Select(x => (x.Texture.Name, x.Texture.Width, x.Texture is SimpleTexture<uint> t ? (int)(t.PixelData[t.PixelData.Length / 2 + t.Width / 2] & 0xff) : -1)).ToList();

    /// <summary>The original of a film and its rules are always those of the original: an HD mod has only pictures</summary>
    [GameDataFact]
    public void TheOriginalStaysWhatItIs()
    {
        var flic = Original(9);
        BuildMod((9, "a", BuildFor(9, flic)));
        var (game, _) = Start();
        var id = new VideoId(AssetType.Video, 9);
        Assert.Equal(flic.Digest, game.Assets.LoadVideo(id).Digest);
        var mods = game.Exchange.Resolve<IModApplier>();
        Assert.False(mods.IsInHd(id));
        Assert.DoesNotContain(MadeUp, mods.GetAssetInfo(id).Filename, StringComparison.Ordinal);
        using var file = mods.OpenHdVideo(id, flic.Digest);
        Assert.NotNull(file);
    }

    /// <summary>The whole animation in HD: as many pictures, in the same time, always the one that belongs to that of the original, at the same place</summary>
    [GameDataFact]
    public void AnAnimationIsShownInHd()
    {
        var flic = Original(10);
        BuildMod((10, "a", BuildFor(10, flic, 2)));
        var (game, _) = Start();
        var animation = Begin(game, "start_anim 10 20 30 2");
        float seconds = flic.Play().FrameSeconds;
        for (int i = 0; i < animation.FrameCount; i++)
        {
            var task = game.Exchange.RaiseA(new UAlbion.Formats.ScriptEvents.PlayEvent(1), null);
            for (int k = 0; k < 400 && Pictures(game) is var p && !(p.Count == 1 && p[0].Name.EndsWith("HD", StringComparison.Ordinal) && Math.Abs(p[0].First - Grey(i)) <= 1); k++)
            {
                Thread.Sleep(5);
                Still(game);
            }

            var picture = Assert.Single(Pictures(game)); // Only one of the two is there
            Assert.Equal(("V:Video.NedsDead:HD", flic.Width * 2), (picture.Name, picture.Width));
            Assert.InRange(picture.First, Grey(i) - 1, Grey(i) + 1);
            Assert.True(animation.IsHd);
            Assert.Equal(i + 1, animation.FramesShown);
            game.Run(seconds + .02f);
            Assert.True(task.IsCompleted);
        }

        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>How long it lasts doesn't depend on the pictures, whatever they are</summary>
    [GameDataTheory]
    [InlineData("good")]
    [InlineData("missing")]
    [InlineData("damaged")]
    [InlineData("none")]
    public void TheTimeIsThatOfTheOriginal(string kind)
    {
        var flic = Original(10);
        var bytes = BuildFor(10, flic, picture: kind == "damaged" ? i => i == 0 ? new byte[50] : null : null);
        BuildMod(kind == "none" ? [] : [(10, "a", kind == "missing" ? null : bytes)]);
        var (game, _) = Start();
        float expected = flic.Play().FrameCount * flic.Play().FrameSeconds;
        for (int i = 0; i < 2; i++)
            Assert.Equal(expected, SoundTestGame.Measure(game, "play_anim 10 0 0 1 3", 20), 0.1f);
        for (int k = 0; k < 400 && kind == "damaged" && game.Observer.Errors.Count == 0; k++) { Thread.Sleep(5); Still(game); } // It is read beside the game
        if (kind is "missing" or "damaged") Assert.Contains("HD film", Assert.Single(game.Observer.Errors), StringComparison.Ordinal);
        else Assert.Empty(game.Observer.Errors);
    }

    /// <summary>In the middle of it, there and back. The number of the picture goes on as if nothing had happened</summary>
    [GameDataFact]
    public void AnAnimationCanBeSwitched()
    {
        var flic = Original(8);
        BuildMod((8, "a", BuildFor(8, flic)));
        var (game, _) = Start(false);
        var animation = Begin(game, "start_anim 8 20 0 1");
        var task = game.Exchange.RaiseA(new UAlbion.Formats.ScriptEvents.PlayEvent(3), null);
        game.Run(0.01f);
        Assert.False(animation.IsHd);
        Assert.Equal(1, animation.FramesShown);
        Toggle(game);
        void Await(bool isHd)
        {
            for (int k = 0; k < 400 && animation.IsHd != isHd; k++) { Thread.Sleep(5); Still(game); }
            Assert.Equal(isHd, animation.IsHd);
            Assert.Single(Pictures(game));
        }

        Await(true);
        Assert.Equal(1, animation.FramesShown);
        Toggle(game);
        Await(false);
        Toggle(game);
        Await(true);
        Assert.Equal(1, animation.FramesShown);
        game.Run(1);
        Assert.True(task.IsCompleted);
        Assert.Equal(3, animation.FramesShown);
        Await(true); // Stands still, and the last one comes nevertheless
        Assert.InRange(Pictures(game)[0].First, Grey(2) - 1, Grey(2) + 1);
    }

    /// <summary>The last picture of the first round leads back to a first one with points of the last. There is no HD picture of that one</summary>
    [GameDataFact]
    public void WhereTheSecondRoundIsDifferentTheOriginalIsShown()
    {
        var flic = Original(8);
        BuildMod((8, "a", BuildFor(8, flic)));
        var player = flic.Play();
        var first = new List<byte[]>();
        for (int i = 0; i < player.FrameCount; i++) { player.NextFrame(); first.Add([.. player.Pixels]); }
        var isSame = new List<bool>();
        for (int i = 0; i < player.FrameCount; i++) { player.NextFrame(); isSame.Add(player.Pixels.AsSpan().SequenceEqual(first[i])); }
        Assert.Contains(false, isSame);
        Assert.Contains(true, isSame);

        var (game, _) = Start();
        var animation = Begin(game, "start_anim 8 20 0 1");
        SoundTestGame.Measure(game, $"play {player.FrameCount}", 20);
        foreach (bool same in isSame)
        {
            SoundTestGame.Measure(game, "play 1", 20);
            for (int k = 0; k < (same ? 400 : 10) && !animation.IsHd; k++) { Thread.Sleep(5); Still(game); }
            Assert.Equal(same, animation.IsHd);
        }
    }

    /// <summary>It ends at once, with the last picture</summary>
    [GameDataFact]
    public void AnAnimationCanBeSkipped()
    {
        var flic = Original(8);
        BuildMod((8, "a", BuildFor(8, flic)));
        var (game, _) = Start();
        var animation = Begin(game, "start_anim 8 20 0 1");
        int count = animation.FrameCount;
        var task = game.Exchange.RaiseA(new UAlbion.Formats.ScriptEvents.PlayEvent(count), null);
        game.Run(0.05f);
        game.Exchange.Raise(new SkipFilmEvent(), null);
        Assert.True(task.IsCompleted);
        for (int k = 0; k < 400 && !animation.IsHd; k++) { Thread.Sleep(5); Still(game); }
        Assert.InRange(Assert.Single(Pictures(game)).First, Grey(count - 1) - 1, Grey(count - 1) + 1);
        game.Exchange.Raise(new UAlbion.Formats.ScriptEvents.ShowMapEvent(), null);
        Assert.Empty(Pictures(game));
    }

    /// <summary>The colours of the map change with the animation, as always, and come back</summary>
    [GameDataFact]
    public void TheColoursOfTheMapChangeAsWithTheOriginal()
    {
        var flic = Original(8);
        List<uint[]> Colours(bool isHd)
        {
            BuildMod((8, isHd ? "a" : "b", BuildFor(8, flic)));
            var (game, _) = Start(isHd);
            uint[] now() => game.Exchange.Resolve<IPaletteManager>().Day.Texture.GetLayerBuffer(0).GetRow(0).ToArray();
            var result = new List<uint[]> { now() };
            Begin(game, "start_anim 8 20 0 1");
            SoundTestGame.Measure(game, "play 2", 20);
            result.Add(now());
            game.Exchange.Raise(new UAlbion.Formats.ScriptEvents.ShowMapEvent(), null);
            result.Add(now());
            return result;
        }

        var (on, off) = (Colours(true), Colours(false));
        Assert.Equal(off, on);
        Assert.NotEqual(on[0], on[1]);
        Assert.Equal(on[0], on[2]);
    }

    /// <summary>The key belongs to the program and not to the film, which any other one ends</summary>
    [GameDataFact]
    public void TheKeyWorksInAFilm()
    {
        BuildMod();
        var (game, _) = Start();
        game.Exchange.Attach(new UAlbion.Game.Input.InputManager()).Attach(new UAlbion.Game.Veldrid.Input.InputBinder());
        game.Exchange.Raise(new PushInputModeEvent(UAlbion.Formats.Config.InputMode.Film), null);
        int toggled = 0, skipped = 0;
        game.Exchange.Attach(new Listener(() => toggled++, () => skipped++));
        foreach (bool isDown in new[] { true, false })
            game.Exchange.Raise(new UAlbion.Core.Veldrid.Events.KeyboardInputEvent { KeyEvents = [new Veldrid.Sdl2.KeyEvent(0, 0, isDown, false, Veldrid.Sdl2.Key.F11, default, Veldrid.Sdl2.ModifierKeys.None)], InputEvents = [] }, null);
        Assert.Equal((1, 0), (toggled, skipped));
    }

    sealed class Listener : Api.Eventing.Component
    {
        public Listener(Action toggle, Action skip) { On<ToggleHdGraphicsEvent>(_ => toggle()); On<SkipFilmEvent>(_ => skip()); }
    }

    // A film of 20 pictures with 8 x 8 points, 0.1 s each
    static SmackerFile MadeUpFilm => FilmPlayerTests.BuildFilm();

    /// <summary>F11 and the options work in the middle of a film, in both directions, and neither the time nor the picture jumps. The rest of the game changes when it is over</summary>
    [GameDataFact]
    public void AFilmCanBeSwitched()
    {
        var original = MadeUpFilm;
        BuildMod((Intro.Id, "b", Build(Intro.Id, 8, 8, 20, original.Digest.ToArray())), (Intro.Id, "a", Build(Intro.Id, 8, 8, 21, SomeDigest))); // The other one is of another edition
        var (game, _) = Start(false);
        bool isOver = false;
        var film = new Film(Intro, () => isOver = true, original);
        var videos = (VideoManager)game.Exchange.Resolve<IVideoManager>();
        typeof(Api.Eventing.Component).GetMethod("AttachChild", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.MakeGenericMethod(typeof(Film)).Invoke(videos, [film]);
        Assert.True(videos.IsFilmRunning);
        game.Run(0.35f);
        Assert.False(film.IsHd);
        int before = film.Frame;
        Toggle(game);
        for (int k = 0; k < 400 && !film.IsHd; k++) { Thread.Sleep(5); Still(game); }
        Assert.True(film.IsHd);
        Assert.Equal(before, film.Frame);
        Assert.InRange(Assert.Single(Pictures(game), x => x.Name.EndsWith("HD", StringComparison.Ordinal)).First, Grey(before) - 1, Grey(before) + 1);
        Assert.False(game.Exchange.Resolve<IModApplier>().IsHd);

        Toggle(game);
        Still(game);
        Assert.False(film.IsHd);
        Assert.Equal(before, film.Frame);
        Toggle(game);
        Still(game);
        Assert.True(film.IsHd); // It was still there
        float time = 0;
        for (; !isOver && time < 5; time += 1 / 30f) game.Run(1 / 31f);
        Assert.Equal(1.65f, time, 0.2f);
        game.Run(0.5f);
        Assert.True(game.Exchange.Resolve<IModApplier>().IsHd);
        Assert.Empty(game.Observer.Errors);
    }

    [GameDataFact]
    public void AFilmFromAnotherEditionStaysTheOriginal()
    {
        BuildMod((Intro.Id, "a", Build(Intro.Id, 8, 8, 20, SomeDigest)));
        var (game, _) = Start();
        var film = new Film(Intro, () => { }, MadeUpFilm);
        game.Exchange.Attach(film);
        var log = new List<string>();
        game.Exchange.Attach(new LogListener(log));
        for (int i = 0; i < 10; i++) { game.Run(0.1f); Assert.False(film.IsHd); }
        Assert.Empty(game.Observer.Errors);
        for (int i = 0; i < 2; i++) Assert.Null(game.Exchange.Resolve<IModApplier>().OpenHdVideo(Intro, new byte[32]));
        Assert.Single(log, x => x.Contains("another edition", StringComparison.Ordinal)); // Told once, as it is no fault
    }

    sealed class LogListener : Api.Eventing.Component
    {
        public LogListener(List<string> log) => On<Api.Eventing.LogEvent>(e => log.Add($"{e.Severity}: {e.Message}"));
    }

    sealed class BrokenDecoder : PictureDecoder
    {
        protected override void WarmUp() => throw new InvalidOperationException("made up");
    }

    /// <summary>An exception on a thread of its own would end the whole program</summary>
    [GameDataFact]
    public void WithoutTheWarmUpTheGameGoesOn()
    {
        BuildMod();
        var log = new List<string>();
        var (game, _) = Start(decoder: new BrokenDecoder(), log: log);
        for (int k = 0; k < 400 && !log.Exists(x => x.Contains("made up", StringComparison.Ordinal)); k++) { Thread.Sleep(5); Still(game); }
        Assert.StartsWith("Warning", Assert.Single(log, x => x.Contains("made up", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>The same one again: it is in HD once more, and only once</summary>
    [GameDataFact]
    public void AFilmCanBeginAgain()
    {
        if (!File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", "CREDITS.SMK"))) return;
        VideoId id = Base.Video.Credits;
        var original = HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadFilm(id);
        var jpeg = Jpeg(original.Width, original.Height, 100);
        BuildMod((id.Id, "a", Build(id.Id, original.Width, original.Height, original.FrameCount, original.Digest.ToArray(), 1, _ => jpeg)));
        var (game, _) = Start();
        var film = new Film(id, () => { });
        for (int i = 0; i < 2; i++)
        {
            game.Exchange.Attach(film);
            game.Run(0.1f);
            for (int k = 0; k < 400 && !film.IsHd; k++) { Thread.Sleep(5); Still(game); }
            Assert.True(film.IsHd);
            Assert.Single(Pictures(game), x => x.Name.EndsWith("HD", StringComparison.Ordinal));
            film.Remove();
            Assert.False(film.IsHd);
        }

        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>What the digest in an HD film has to be: SHA-256 of the entry in the library, and of the whole film</summary>
    [GameDataFact]
    public void DigestsAreThoseOfTheFiles()
    {
        var library = Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "XLDLIBS", "ENGLISH", "FLICS0.XLD");
        if (!File.Exists(library)) return;
        var bytes = File.ReadAllBytes(library);
        int count = BitConverter.ToUInt16(bytes, 6), offset = 8 + 4 * count;
        for (int i = 0; i < count; i++)
        {
            int size = BitConverter.ToInt32(bytes, 8 + 4 * i);
            if (size > 0 && i + 1 is 1 or 9 or 19)
                Assert.Equal(SHA256.HashData(bytes.AsSpan(offset, size)), Original(i + 1).Digest);
            offset += size;
        }

        var film = Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", "CREDITS.SMK");
        if (File.Exists(film))
            Assert.Equal(SHA256.HashData(File.ReadAllBytes(film)), HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadFilm(Base.Video.Credits).Digest.ToArray());
    }
}
