using System;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Combat;

public class VisualCombatTile : UiElement
{
    const int Width = 32;
    const int Height = 24;
    // const int SpriteHeight = 48;

    readonly int _tileIndex;
    readonly IReadOnlyBattle _battle;
    readonly UiSpriteElement _sprite;
    readonly Button _button;
    readonly SimpleText _hpText;
    readonly UiSpriteElement _order;
    readonly TileFrame _frame;
    readonly DamageSign _damage;
    uint _allowed;
    uint _refused;
    bool _areRows;
    uint _highlighted;

    public SpriteId Icon
    {
        get => _sprite.Id;
        set
        {
            if (_sprite.Id == value) return;
            _sprite.Id = value;
            _sprite.SubId = 0; // frame index is per-texture; reset when the occupant changes
            _sprite.IsActive = !value.IsNone;
        }
    }

    public VisualCombatTile(int tileIndex, IReadOnlyBattle battle)
    {
        On<PostEngineUpdateEvent>(_ => OnPostUpdate());
        On<CombatSquaresEvent>(e => (_allowed, _refused, _areRows) = (e.Allowed, e.Refused, e.AreRows));
        On<CombatTargetHighlightEvent>(e => _highlighted = e.Squares);
        _tileIndex = tileIndex;
        _battle = battle ?? throw new ArgumentNullException(nameof(battle));
        _sprite = new UiSpriteElement(SpriteId.None) { IsActive = false, Flags = SpriteFlags.BottomAligned };
        _hpText = new SimpleText(string.Empty);
        _order = new UiSpriteElement(SpriteId.None) { IsActive = false };
        _frame = new TileFrame(Width, Height) { IsActive = false };
        _damage = new DamageSign(-8);

        var stack =
            new VerticalStacker(
                    new Spacing(Width, Height),
                    _sprite
            )
            {
                Greedy = false
            };

        var layers = new LayerStacker(stack, _order, _hpText, _frame, _damage);

        // No room between the border and what is inside: figure, frame and signs begin in the corner of the square
        _button = new Button(layers) { Margin = 0, Padding = -1 }
            .OnHover(() => Hover?.Invoke())
            .OnBlur(() => Blur?.Invoke())
            .OnClick(() => Click?.Invoke())
            .OnRightClick(() => RightClick?.Invoke())
            .OnDoubleClick(() => DoubleClick?.Invoke())
            .OnButtonDown(() => ButtonDown?.Invoke());
        AttachChild(_button);
    }

    // Idle animation: cycle the tactical sprite's frames like the original's combat grid.
    // PostEngineUpdate fires per render frame; stepping every 15 gives ~4 fps at 60 Hz.
    const int FramesPerAnimStep = 15;
    int _frameCounter;

    void OnPostUpdate()
    {
        ICombatParticipant mob = _battle.GetTile(_tileIndex);
        Icon = mob == null ? SpriteId.None : mob.Effective.TacticalGfx;

        var action = mob?.SheetId.Type == UAlbion.Config.AssetType.PartySheet ? _battle.GetOrder(mob).Action : CombatAction.None;
        _order.Id = action == CombatAction.None ? SpriteId.None : (SpriteId)(Base.CoreGfx)((int)Base.CoreGfx.CombatMove + (int)action - 1);
        _order.IsActive = action != CombatAction.None;
        UpdateFrame();

        int damage = mob == null ? 0 : _battle.GetLastDamage(mob);
        if (damage > 0)
            _damage.Show(damage);
        else
            _damage.IsActive = false;

        // View of Life: show monster LP on the grid while the spell is active.
        _hpText.Text =
            _battle.IsLifeVisible
            && mob != null
            && mob.SheetId.Type == UAlbion.Config.AssetType.MonsterSheet
                ? _battle.GetLifePoints(mob).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;

        if (++_frameCounter % FramesPerAnimStep != 0 || _sprite.Id.IsNone)
            return;

        var texture = Assets.LoadTexture(_sprite.Id);
        int frames = texture?.Regions?.Count ?? 1;
        if (frames > 1)
            _sprite.SubId = (_sprite.SubId + 1) % frames;
    }

    // The squares to choose from and those that are taken blink in turns, like in the original
    const int FramesPerBlink = 16;

    void UpdateFrame()
    {
        bool isOn = _frameCounter / FramesPerBlink % 2 == 0;
        CommonColor? colour = null;
        if (_battle.HasTrap(_tileIndex))
            colour = CommonColor.Orange3;
        if (CombatGrid.Contains(_highlighted, _tileIndex) || isOn && CombatGrid.Contains(_allowed, _tileIndex))
            colour = CommonColor.Green6;
        if (!isOn && CombatGrid.Contains(_refused, _tileIndex))
            colour = CommonColor.Orange5;

        int column = _tileIndex % CombatGrid.Columns;
        _frame.HasLeftSide = !_areRows || column == 0;
        _frame.HasRightSide = !_areRows || column == CombatGrid.Columns - 1;
        _frame.IsActive = colour != null;
        if (colour != null)
            _frame.Color = colour.Value;
    }

    // public ButtonState State { get => _frame.State; set => _frame.State = value; }
    public override Vector2 GetSize() => new(Width, Height);
    public VisualCombatTile OnClick(Action callback) { Click += callback; return this; }
    public VisualCombatTile OnRightClick(Action callback) { RightClick += callback; return this; }
    public VisualCombatTile OnDoubleClick(Action callback) { DoubleClick += callback; return this; }
    public VisualCombatTile OnButtonDown(Action callback) { ButtonDown += callback; return this; }
    public VisualCombatTile OnHover(Action callback) { Hover += callback; return this; }
    public VisualCombatTile OnBlur(Action callback) { Blur += callback; return this; }

    event Action Click;
    event Action DoubleClick;
    event Action RightClick;
    event Action ButtonDown;
    event Action Hover;
    event Action Blur;

    public bool Hoverable { get => _button.Hoverable; set => _button.Hoverable = value; }
    public bool SuppressNextDoubleClick { get => _button.SuppressNextDoubleClick; set => _button.SuppressNextDoubleClick = value; }

    // ReSharper disable once UnusedParameter.Local
    static void Rebuild(in Rectangle extents)
    {
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        Rebuild(extents);
        return base.Render(extents, order, parent);
    }
}