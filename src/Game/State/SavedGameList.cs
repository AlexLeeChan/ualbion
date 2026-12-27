using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api;
using UAlbion.Config;

namespace UAlbion.Game.State;

/// <summary>
/// The saved games in the order of the lists: the newest one first, whatever its place, and the automatic ones among them. When somebody saves, a new one comes before
/// all of them. A row knows its place, its number in the list isn't one
/// </summary>
/// <param name="rowsPerPage">How many are seen at once</param>
public sealed class SavedGameList(int rowsPerPage)
{
    public const ushort HighestPlace = 99;

    /// <param name="Place">The number of the file</param>
    /// <param name="Info">Null if nothing is there yet</param>
    public readonly record struct Row(ushort Place, SavedGameInfo Info);

    public static string GetPath(IPathResolver resolver, int place)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return resolver.ResolvePath($"$(SAVES)/SAVE.{place:D3}");
    }

    public IReadOnlyList<Row> Rows { get; private set; } = [];
    /// <summary>The number of the row that Enter stands for</summary>
    public int Chosen { get; private set; }
    public int Page => Chosen / rowsPerPage;
    public int PageCount => Math.Max(1, (Rows.Count + rowsPerPage - 1) / rowsPerPage);
    /// <summary>The numbers of the rows on this page</summary>
    public IEnumerable<int> Visible => Enumerable.Range(Page * rowsPerPage, Math.Min(rowsPerPage, Rows.Count - Page * rowsPerPage));

    /// <summary>Can be called again when something has been saved meanwhile: the same saved game stays chosen, wherever it is now</summary>
    public void Load(IFileSystem disk, IPathResolver resolver, bool isSaving)
    {
        Row? before = Chosen < Rows.Count ? Rows[Chosen] : null;
        Rows = Read(disk, resolver, isSaving);
        Chosen = before is { } row ? Math.Max(0, Rows.ToList().FindIndex(x => row.Info == null ? x.Info == null : x.Info != null && x.Place == row.Place)) : 0;
    }

    /// <summary>All of them, the newest first</summary>
    /// <param name="isSaving">
    /// Before them the next empty place. The others aren't listed, one of them is the next as soon as this one is used. The last two are never offered: the program writes
    /// there by itself, without asking, and with a key that doesn't ask either
    /// </param>
    public static List<Row> Read(IFileSystem disk, IPathResolver resolver, bool isSaving)
    {
        var used = new List<Row>();
        var empty = new List<ushort>();
        for (ushort i = 1; i <= HighestPlace; i++)
        {
            if (SavedGameInfo.Load(disk, GetPath(resolver, i)) is { } info)
                used.Add(new Row(i, info));
            else if (i < Autosaver.AutosaveSlot)
                empty.Add(i);
        }

        // Whole seconds, more isn't known of ours either
        var rows = used.OrderByDescending(x => x.Info.SavedAt?.ToUnixTimeSeconds() ?? long.MinValue).ThenBy(x => x.Place).ToList();
        if (isSaving && empty.Count > 0)
            rows.Insert(0, new Row(empty[0], null));
        return rows;
    }

    /// <summary>True if it is another one than before</summary>
    public bool Choose(int row)
    {
        row = Math.Clamp(row, 0, Math.Max(0, Rows.Count - 1));
        bool isAnother = row != Chosen;
        Chosen = row;
        return isAnother;
    }

    public bool Move(int rows, int pages) => Choose((int)Math.Clamp(Chosen + rows + (long)pages * rowsPerPage, 0, HighestPlace + 1));

    /// <summary>To the first row there</summary>
    public bool TurnPage(int pages) => Page + pages >= 0 && Page + pages < PageCount && Choose((Page + pages) * rowsPerPage);
}
