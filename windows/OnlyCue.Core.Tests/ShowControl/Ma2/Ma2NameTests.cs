using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using static OnlyCue.Core.Tests.ShowControl.Ma2.Ma2TestFixtures;

namespace OnlyCue.Core.Tests.ShowControl.Ma2;

/// <summary>What grandMA2 accepts and shows, as tested on onPC 3.9.63 (#908).</summary>
public sealed class Ma2NameTests
{
    [Theory]
    [InlineData("Rock & Roll", "Rock Roll")] // Error #13 in a label
    [InlineData("A,B;C?", "A B C")]
    [InlineData("Go! [Remix] {x} ~$5", "Go Remix x 5")]
    [InlineData(@"a\b^c|d", "a b c d")] // Error #3 in any command
    [InlineData("Don't Stop (Live) #1 - 50% * a/b.c:d <e>=@_`+", "Don't Stop (Live) #1 - 50% * a/b.c:d <e>=@_`+")]
    [InlineData("夜曲　Live", "Live")]
    [InlineData("---", "---")]
    [InlineData("Катюша", "Катюша")] // no ASCII at all, but shown
    [InlineData("Cafe\u0301 Set", "Cafe Set")] // a file name from a Mac, as macOS sends it
    [InlineData("周杰倫 × 五月天", "OnlyCue 12")]
    [InlineData("周杰倫 × Mayday", "x Mayday")]
    [InlineData("Jay (Live) × Mayday", "Jay (Live) x Mayday")]
    [InlineData("\ufffd\ufffd - \ufffd", "OnlyCue 12")]
    [InlineData("Don’t Stop – Live", "Don't Stop - Live")]
    [InlineData("!?", "OnlyCue 12")]
    [InlineData("告白氣球 ()", "OnlyCue 12")]
    [InlineData("a\u007fb", "ab")]
    public void Sanitize_KeepsWhatALabelAccepts(string raw, string expected) =>
        Assert.Equal(expected, Ma2Name.Sanitize(raw, 12));

    [Theory]
    [InlineData("Intro & Verse", "Song", "Intro Verse")]
    [InlineData("Café Über", "Song", "Café Über")] // onPC shows accents
    [InlineData("晴天", "Sunny Day", "Sunny Day")]
    [InlineData("晴天", "晴天", "OnlyCue 12")]
    [InlineData("  ", "Song", "Song")]
    [InlineData(null, "Song", "Song")]
    [InlineData("OnlyCue 12", "Song", "OnlyCue 12")]
    public void SequenceName_PrefersAUsableTypedName(string? typed, string song, string expected) =>
        Assert.Equal(expected, Ma2Name.SequenceName(typed, song, 12));

    [Theory]
    [InlineData("Verse 1, go! [A] & $5; ok? ~{}", "Verse 1, go! [A] & $5; ok? ~{}")]
    [InlineData("say \"hi\" a|b^c\\d", "say hi a b c d")]
    [InlineData("副歌", "")] // shown blank; empty shows "Cue <n>"
    [InlineData("副歌！", "")]
    [InlineData("副歌 2", "2")]
    [InlineData("Refrão", "Refrão")]
    [InlineData("Куплет Ґ, Άλφα Ω, Łódź Œ", "Куплет Ґ, Άλφα Ω, Łódź Œ")] // onPC shows these letters
    [InlineData("Šárka Ò Ý Сѐ ἀρχή", "Sárka O Y Се αρχή")] // and these as blank
    [InlineData("Cafe\u0301", "Café")] // decomposed, as in file names from a Mac
    [InlineData("8×2 bars, 45° ±3", "8x2 bars, 45° ±3")]
    [InlineData("Verse→Chorus～Out −3", "Verse Chorus-Out -3")]
    [InlineData("Chorus〜Out, don´t", "Chorus-Out, don't")]
    [InlineData("副歌 × 主歌", "")]
    [InlineData("副歌 (×2)", "(x2)")]
    [InlineData("Beyoncé × Катя", "Beyoncé x Катя")]
    [InlineData("\ufffd - \ud83c \ufffe", "")]
    [InlineData("Don’t “stop” – go", "Don't stop - go")]
    [InlineData("Intro，Verse…Chorus（x2）", "Intro Verse Chorus x2")]
    [InlineData("\ud83c x", "x")] // half an emoji
    [InlineData("???", "???")]
    public void CueText_KeepsWhatACueNameAccepts(string raw, string expected) =>
        Assert.Equal(expected, Ma2Name.CueText(raw));

    [Theory]
    [InlineData("OnlyCue 1", "告白氣球", null)] // saved before the slot was changed
    [InlineData("OnlyCue 1", "Live", "OnlyCue 1")]
    [InlineData("OnlyCue Live", "告白氣球", "OnlyCue Live")]
    public void Saved_DropsAnOldDefaultOfAnotherSlot(string saved, string song, string? expected) =>
        Assert.Equal(expected, Ma2Name.Saved(saved, song, 18));

    [Fact]
    public void Note_IsCleanedLineByLine() =>
        Assert.Equal("wait for band\n2 beats", Ma2Name.Note("wait for band\r\n等鼓手\n2 beats 後"));

    private static MediaItem RiskySong() => Item(
        "x.wav", [NamedCue(1, "副歌", "等鼓手"), NamedCue(2, "Drop & go", "a|b")], alternateName: "Rock & Roll 夜曲");

    private static Cue NamedCue(double number, string name, string notes)
    {
        var cue = Cue(number, number, name: name);
        cue.Notes = notes;
        return cue;
    }

    /// <summary>Everything grandMA2 rejects or shows blank, in the names of a command.</summary>
    private static void AssertAccepted(IEnumerable<string> commands)
    {
        foreach (var command in commands)
        {
            var name = command.Contains('"', StringComparison.Ordinal) ? command[(command.IndexOf('"') + 1)..command.LastIndexOf('"')] : "";
            Assert.DoesNotContain(command, character => character > 0xFF || "\\^|".Contains(character, StringComparison.Ordinal));
            if (command.StartsWith("Label", StringComparison.Ordinal))
            {
                Assert.DoesNotContain(name, character => "!$&,;?[]{}~".Contains(character, StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData(null, "Rock Roll")]
    [InlineData("晴天", "Rock Roll")]
    [InlineData("Night & Day", "Night Day")]
    public void EveryPushPath_SendsOnlyAcceptedNames(string? savedName, string label)
    {
        var item = RiskySong();
        var target = Target(18, 3, sequenceName: savedName);
        var document = CueListDocument.CreateNew();
        document.Model.Items = [item];

        var single = Ma2PushRequestBuilder.CommandOutcome(item, target, SmpteFramerate.Fps30).Ready!;
        var batch = Ma2BatchPushPlan.Build([new(item.Id, target)], document, null, SmpteFramerate.Fps30)[0].Commands;
        var plan = Ma2PushRequestBuilder.Outcome(item, target, SmpteFramerate.Fps30, "s", "d").Ready!;

        AssertAccepted(single);
        Assert.Equal(single, batch);
        Assert.Contains($"Label Sequence 18 \"{label}\"", single);
        Assert.Contains("Store Sequence 18 Cue 1 \"\" /nc", single);
        Assert.Contains("Store Sequence 18 Cue 2 \"Drop & go\" /nc", single);
        Assert.DoesNotContain(single, command => command.StartsWith("Assign Sequence 18 Cue 1 /info", StringComparison.Ordinal));
        Assert.Contains("Assign Sequence 18 Cue 2 /info=\"a b\"", single);

        AssertAccepted(plan.Commands);
        Assert.Contains($"Label Timecode 3 \"{label} TC\"", plan.Commands);
        Assert.DoesNotContain(plan.SequenceUpload.Xml + plan.TimecodeUpload.Xml, character => character > 0xFF);

        // The project keeps its own names.
        Assert.Equal("Rock & Roll 夜曲", item.ResolvedName);
        Assert.Equal(["副歌", "Drop & go"], item.Cues.Select(cue => cue.Name));
        Assert.Equal(["等鼓手", "a|b"], item.Cues.Select(cue => cue.Notes));
    }

    [Theory]
    [InlineData("Set * <One>", "Set One 18")]
    [InlineData("***", "OnlyCue 18")]
    [InlineData("It`s Café", "It s Caf 18")] // Error #42 on import
    [InlineData("Night Live", "Night Live 18")]
    public void Plugin_IsNamedAfterTheSequence_AsAFileThatCanBeWrittenAndImported(string song, string expected)
    {
        var bundle = Ma2PushRequestBuilder.PluginOutcome(
            Item("x.wav", [Cue(1)], alternateName: song), Target(18, 3, sequenceName: song), SmpteFramerate.Fps30, "d").Ready!;

        Assert.Equal($"OnlyCue_{expected}.xml", bundle.ManifestFilename);
        Assert.Contains($"name=\"{expected}\"", bundle.ManifestXml, StringComparison.Ordinal);
    }

    [Fact]
    public void Plugins_OfDifferentSlots_AreDifferentFiles()
    {
        string File(string song, int slot) => Ma2PushRequestBuilder.PluginOutcome(
            Item("x.wav", [Cue(1)], alternateName: song), Target(slot), SmpteFramerate.Fps30, "d").Ready!.LuaFilename;

        string[] files = [File("夜曲 Live", 1), File("晴天 Live", 2), File("Live 2", 3), File("A/B", 4), File("A:B", 5), File("告白氣球", 6), File("OnlyCue 6", 7)];
        Assert.Equal("OnlyCue_Live 1_PLUGIN.lua", files[0]);
        Assert.Equal(files.Length, files.Distinct().Count());
    }

    [Fact]
    public void AnyCharacter_IsHandled()
    {
        var characters = Enumerable.Range(0, 0x10000).Select(character => ((char)character).ToString())
            .Concat(Enumerable.Range(1, 16).SelectMany(plane => new[] { 0xFFFE, 0xFFFF }.Select(last => char.ConvertFromUtf32((plane << 16) + last))));
        foreach (var character in characters)
        {
            var text = $"a-{character}b"; // the dash keeps an accent from joining the a
            Assert.StartsWith("a-", Ma2Name.CueText(text), StringComparison.Ordinal);
            Assert.StartsWith("a-", Ma2Name.Sanitize(text, 1), StringComparison.Ordinal);
        }
    }
}

/// <summary>The MA name of each song in the batch sheet (#908).</summary>
public sealed class Ma2BatchMaNameTests
{
    private static Ma2BatchPushModel Model(params MediaItem[] items)
    {
        var model = Ma2BatchPushModel.ForProject(new ProjectModel { Items = [.. items] }, preselect: null);
        foreach (var row in model.Rows)
        {
            row.IsSelected = true;
        }

        return model;
    }

    private static MediaItem Song(string name, params Cue[] cues) => Item("x.wav", cues.Length > 0 ? cues : [Cue(1)], alternateName: name);

    [Fact]
    public void Row_ShowsTheNameThatWillBeSent()
    {
        var model = Model(Song("Rock & Roll"), Song("告白氣球"));

        Assert.Equal(["Rock Roll", "OnlyCue 2"], model.Rows.Select(row => row.MaName));
        Assert.All(model.Rows, row => Assert.Null(model.Target(row).SequenceName));

        model.Rows[1].SlotText = "14";
        Assert.Equal("OnlyCue 14", model.Rows[1].MaName);
    }

    [Fact]
    public void TypedName_IsCleaned_AndGoesIntoTheTarget()
    {
        var model = Model(Song("告白氣球"));
        var row = model.Rows[0];

        row.MaName = "Love & Balloon";
        Assert.Equal("Love Balloon", row.MaName);
        Assert.Equal("Love Balloon", model.Target(row).SequenceName);

        row.MaName = "";
        Assert.Equal("OnlyCue 1", row.MaName);
        Assert.Null(model.Target(row).SequenceName);
    }

    [Fact]
    public void TypingTheDefaultName_DoesNotSaveIt()
    {
        var model = Model(Song("告白氣球"));
        model.Rows[0].MaName = "OnlyCue 1";
        model.Rows[0].SlotText = "9";
        Assert.Equal("OnlyCue 9", model.Rows[0].MaName);
    }

    /// <summary>Nothing tells it from a default that an older version saved, so the field says so at once.</summary>
    [Fact]
    public void TypingTheDefaultOfAnotherSlot_ShowsTheDefault_IfTheSongHasNoUsableName()
    {
        var model = Model(Song("告白氣球"));
        model.Rows[0].MaName = "OnlyCue 7";
        Assert.Equal("OnlyCue 1", model.Rows[0].MaName);
        Assert.Null(model.Target(model.Rows[0]).SequenceName);
    }

    [Fact]
    public void SavedName_IsShown_UnlessNothingOfItCanBe()
    {
        var saved = Song("晴天 Live");
        saved.Ma2PushTarget = Target(5, sequenceName: "Sunny");
        var unusable = Song("Sunny Day");
        unusable.Ma2PushTarget = Target(6, sequenceName: "晴天");

        Assert.Equal(["Sunny", "Sunny Day"], Model(saved, unusable).Rows.Select(row => row.MaName));
    }

    [Fact]
    public void NameIssues_CountNotesThatAreNotSent()
    {
        var song = Song("Named", Cue(1), Cue(2), Cue(3));
        song.Cues[0].Notes = "等鼓手";
        song.Cues[1].Notes = "2 beats 後";

        Assert.Equal([new Ma2BatchPushModel.NameIssue.UnsentNotes("Named", 1)], Model(song).NameIssues());
    }

    [Fact]
    public void SavedDefaultName_StillFollowsTheSlot()
    {
        // The single-song sheet of 0.32 saved the default as if it had been typed.
        var song = Song("告白氣球");
        song.Ma2PushTarget = Target(5, sequenceName: "OnlyCue 5");
        var model = Model(song);

        model.Rows[0].SlotText = "7";

        Assert.Equal("OnlyCue 7", model.Rows[0].MaName);
        Assert.Null(model.Target(model.Rows[0]).SequenceName);
        Assert.IsType<Ma2BatchPushModel.NameIssue.NoUsableName>(Assert.Single(model.NameIssues()));
    }

    [Fact]
    public void SavedDefaultName_GivesWayToANameThatCanBeShown()
    {
        var song = Song("Катюша");
        song.Ma2PushTarget = Target(5, sequenceName: "OnlyCue 5");

        Assert.Equal("Катюша", Model(song).Rows[0].MaName);
        Assert.Equal("Катюша", Ma2TargetForm.From(song).SequenceName);
    }

    [Fact]
    public void TypedFallbackName_IsKept()
    {
        var saved = Song("Live");
        saved.Ma2PushTarget = Target(5, sequenceName: "OnlyCue 5");
        var model = Model(saved, Song("Encore"));
        Assert.Equal("OnlyCue 5", model.Rows[0].MaName);

        model.Rows[1].MaName = "OnlyCue 7";
        model.Rows[1].SlotText = "7";

        var item = Song("Encore");
        Assert.Equal("OnlyCue 7", model.Rows[1].MaName);
        Assert.Equal("OnlyCue 7", Ma2PushRequestBuilder.ResolvedSequenceName(item, model.Target(model.Rows[1])));
    }

    [Fact]
    public void ASongReallyNamedLikeTheFallback_IsNoIssue() => Assert.Empty(Model(Song("OnlyCue 1!")).NameIssues());

    [Fact]
    public void NameIssues_FindSharedFallbackAndUnnamed_AmongTheSelectedSongs()
    {
        var typeId = Guid.NewGuid();
        var model = Model(
            Song("晴天 Live"), Song("夜曲 Live"), Song("告白氣球"),
            Song("Named", Cue(1, name: "副歌"), Cue(2, name: "Verse"), Cue(3, name: ""), Cue(4, typeId: typeId, name: "橋段")));

        Assert.Equal(
            [
                new Ma2BatchPushModel.NameIssue.SharedName("Live", 2),
                new Ma2BatchPushModel.NameIssue.NoUsableName("告白氣球", "OnlyCue 3"),
                new Ma2BatchPushModel.NameIssue.UnnamedCues("Named", 2)
            ],
            model.NameIssues());
        Assert.True(model.CanPush);

        model.IncludedTypeIds.Add(typeId);
        Assert.Contains(new Ma2BatchPushModel.NameIssue.UnnamedCues("Named", 1), model.NameIssues());
        model.IncludedTypeIds.Clear();

        model.Rows[1].MaName = "Nocturne";
        model.Rows[2].MaName = "Balloon";
        model.Rows[3].IsSelected = false;
        Assert.Empty(model.NameIssues());
    }
}
