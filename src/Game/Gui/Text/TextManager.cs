using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Game.Entities;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public class TextManager : GameServiceComponent<ITextManager>, ITextManager
{
    // Resolve the font for a block, falling back to the White ink when the requested ink has no
    // font (only inks 1/2/6/7 ship; a string carrying an out-of-range colour token — e.g. ink 66 —
    // must NOT crash the whole game during text layout, which it used to via AssetNotFoundException).
    MetaFont ResolveFont(TextBlock block)
    {
        const Base.Font family = Base.Font.Regular;
        var font = Assets.LoadFont(family, block.InkId);
        if (font == null)
        {
            Warn($"No font for {family}.{block.InkId} — falling back to White ink");
            font = Assets.LoadFont(family, Base.Ink.White);
        }
        return font;
    }

    // Nothing but the end of a line shows these. Usually they are gone before, but not every text is broken into lines
    static string WithoutSoftHyphens(string text) => text?.Replace($"{Tokeniser.SoftHyphen}", "", StringComparison.Ordinal);

    const string EndOfSentence = ".,;:!?";

    // Big letters are the same ones twice as large
    static int ScaleOf(TextBlock block) => block.Style == TextStyle.Big ? 2 : 1;

    public Vector2 Measure(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        int offset = 0;
        var font = ResolveFont(block);
        if (font == null || block.Text == null)
            return Vector2.Zero;

        int scale = ScaleOf(block);
        var text = WithoutSoftHyphens(block.Text);
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            int nextIndex = index + 1;
            var nextChar = nextIndex < text.Length ? text[nextIndex] : ' ';
            offset += font.GetAdvance(c, nextChar) * scale;
            if (block.Style is TextStyle.Fat or TextStyle.FatAndHigh)
                offset++;
        }

        return new Vector2(offset + scale, (font.Definition.LineHeight + 1) * scale); // Room for the drop shadow
    }

    public PositionedSpriteBatch BuildRenderable(TextBlock block, DrawLayer layer, Rectangle? scissorRegion, object caller)
    {
        ArgumentNullException.ThrowIfNull(block);
        var sm = Resolve<IBatchManager<SpriteKey, SpriteInfo>>();
        var window = Resolve<IGameWindow>();

        var font = ResolveFont(block)
                   ?? throw new AssetNotFoundException("Could not load the base White font — broken game data");
        var text = WithoutSoftHyphens(block.Text) ?? "";
        var isFat = block.Style is TextStyle.Fat or TextStyle.FatAndHigh;

        int offset = 0, scale = ScaleOf(block);
        var flags = SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.ClampEdges;
        scissorRegion = scissorRegion == null ? null : Resolve<IGameWindow>().UiToPixel(scissorRegion.Value);
        var key = new SpriteKey(font.Texture, SpriteSampler.Point, layer, flags, scissorRegion);

        int displayableCharacterCount = 0;
        foreach (var c in text)
            if (font.SupportsCharacter(c))
                displayableCharacterCount++;

        int instanceCount = displayableCharacterCount * (isFat ? 4 : 2);
        var lease = sm.Borrow(key, instanceCount, caller);

        bool lockWasTaken = false;
        var instances = lease.Lock(ref lockWasTaken);
        try
        {
            int n = 0;
            for (var index = 0; index < text.Length; index++)
            {
                var c = text[index];
                int nextIndex = index + 1;
                var nextChar = nextIndex < text.Length ? text[nextIndex] : ' ';

                if (!font.SupportsCharacter(c))
                {
                    offset += font.Definition.SpaceSize * scale;
                    continue;
                }

                var subImage = font.GetRegion(c);

                // Adjust texture coordinates slightly to avoid bleeding
                // var texOffset = subImage.TexOffset.Y + 0.1f / font.Height;

                var normPosition = window.UiToNormRelative(offset, -font.Definition.GetTop(c) * scale);
                var baseInstance = new SpriteInfo(SpriteFlags.TopLeft, new Vector3(normPosition, 0),
                    window.UiToNormRelative(subImage.Size * scale), subImage);

                instances[n] = baseInstance;
                instances[n + 1] = baseInstance;
                if (isFat)
                {
                    instances[n + 2] = baseInstance;
                    instances[n + 3] = baseInstance;

                    instances[n].OffsetBy(new Vector3(window.UiToNormRelative(2, 1), 0));
                    instances[n].Flags |= SpriteFlags.DropShadow;

                    instances[n + 1].OffsetBy(new Vector3(window.UiToNormRelative(1, 1), 0));
                    instances[n + 1].Flags |= SpriteFlags.DropShadow;

                    instances[n + 2].OffsetBy(new Vector3(window.UiToNormRelative(1, 0), 0));
                    offset += 1;
                }
                else
                {
                    instances[n].Flags |= SpriteFlags.DropShadow;
                    instances[n].OffsetBy(new Vector3(window.UiToNormRelative(scale, scale), 0));
                }

                offset += font.GetAdvance(c, nextChar) * scale;
                n += isFat ? 4 : 2;
            }
        }
        finally { lease.Unlock(lockWasTaken); }

        var size = new Vector2(offset + scale, (font.Definition.LineHeight + 1) * scale); // Room for the drop shadow
        return new PositionedSpriteBatch(lease, size);
    }

    public IEnumerable<TextBlock> SplitBlocksToSingleWords(IEnumerable<TextBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        TextBlock previous = null; // The last words on the same line
        bool space = false; // After them
        foreach (var block in blocks)
        {
            if ((block.ArrangementFlags & TextArrangementFlags.NoWrap) != 0)
            {
                previous = null;
                yield return block;
                continue;
            }

            if ((block.ArrangementFlags & TextArrangementFlags.ForceNewLine) != 0)
                previous = null;

            // The colour or the style changes between two words: the space between them stays, whichever side it is on.
            // Some texts have one inside the codes before a full stop as well, that one isn't meant to be seen
            bool isBlank = string.IsNullOrWhiteSpace(block.Text);
            space |= block.Text.StartsWith(' ');
            if (previous != null && !isBlank && space && !EndOfSentence.Contains(block.Text.TrimStart()[0]))
            {
                yield return new TextBlock(previous.BlockId, " ")
                {
                    Alignment = previous.Alignment,
                    InkId = previous.InkId,
                    Style = previous.Style,
                    ArrangementFlags = previous.ArrangementFlags & ~TextArrangementFlags.ForceNewLine
                };
            }

            if (!isBlank)
            {
                previous = block;
                space = block.Text.EndsWith(' ');
            }

            var parts = block.Text.Trim().Split(' ');
            bool first = true;
            foreach (var part in parts)
            {
                if (!first)
                {
                    yield return new TextBlock(block.BlockId, " ")
                    {
                        Alignment = block.Alignment,
                        InkId = block.InkId,
                        Style = block.Style,
                        ArrangementFlags = block.ArrangementFlags & ~TextArrangementFlags.ForceNewLine
                    };

                    if (part.Length > 0)
                    {
                        yield return new TextBlock(block.BlockId, part)
                        {
                            Alignment = block.Alignment,
                            InkId = block.InkId,
                            Style = block.Style,
                            ArrangementFlags = block.ArrangementFlags & ~TextArrangementFlags.ForceNewLine
                        };
                    }
                }
                else
                {
                    yield return new TextBlock(block.BlockId, part)
                    {
                        Alignment = block.Alignment,
                        InkId = block.InkId,
                        Style = block.Style,
                        ArrangementFlags = block.ArrangementFlags
                    };
                    first = false;
                }
            }
        }
    }
}
