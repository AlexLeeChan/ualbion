using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Save;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Status;

public class StatusBar : Dialog
{
    const int MaxPortraits = SavedGame.MaxPartySize;
    const float MessageSeconds = 200 / 20f; // It stays for 200 pictures of the original (Update_Permanent_text_object). We take 20 per second, as in 3D
    static readonly Rectangle DescriptionArea = new(181, 208, 177, 30);
    readonly UiSpriteElement _sprite;
    readonly StatusBarPortrait[] _portraits;
    readonly TextFilter _hoverSource = new(x => { x.Alignment = TextAlignment.Center; return true; });
    readonly TextFilter _descriptionSource = new(x => { x.Alignment = TextAlignment.Left; return true; });
    readonly FixedPosition _hoverTextContainer;
    readonly FixedPosition _descriptionTextContainer;
    float _remainingSeconds; // Of the message

    public StatusBar() : base(DialogPositioning.StatusBar)
    {
        On<HoverTextEvent>(e => _hoverSource.Source = e.Source);
        On<SessionEndingEvent>(_ => Forget());
        OnAsync<DescriptionTextEvent>(Describe);
        On<EngineUpdateEvent>(e =>
        {
            if (_remainingSeconds <= 0)
                return;

            _remainingSeconds -= e.DeltaSeconds;
            if (_remainingSeconds <= 0)
                _descriptionSource.Source = null;
        });

        _sprite = AttachChild(new UiSpriteElement(Base.UiBackground.Slab) { GoesOn = true });
        _sprite.SubId = 1;
        _portraits = new StatusBarPortrait[MaxPortraits];
        for (int i = 0; i < _portraits.Length; i++)
        {
            _portraits[i] = new StatusBarPortrait(i);
            AttachChild(_portraits[i]);
        }

        var hoverText = new UiText(_hoverSource);
        var descriptionText = new UiText(_descriptionSource, DescriptionArea.Width);
        _hoverTextContainer = AttachChild(new FixedPosition(new Rectangle(181, 196, 177, 10), hoverText));
        _descriptionTextContainer = AttachChild(new FixedPosition(DescriptionArea, descriptionText));
    }

    /// <summary>What was told when this screen was last there doesn't count any more</summary>
    protected override void Subscribed()
    {
        base.Subscribed();
        Forget();
    }

    void Forget() => (_hoverSource.Source, _descriptionSource.Source, _remainingSeconds) = (null, null, 0);

    /// <summary>There is room for three lines. A longer text gets a window of its own, and whoever has something to say then waits until it is closed (Set_Permanent_text_object)</summary>
    async AlbionTask Describe(DescriptionTextEvent e)
    {
        // Not measured with the text of the bar: a picture of a scene can hide that, and its letters would stand in the picture then
        bool isLong = e.Source != null && UiText.GetHeight(Resolve<ITextManager>(), e.Source, DescriptionArea.Width) > DescriptionArea.Height;
        (_descriptionSource.Source, _remainingSeconds) = isLong ? (null, 0) : (e.Source, MessageSeconds);
        if (!isLong)
            return;

        await RaiseA(new ShowMessageEvent(e.Source));
    }

    public override Vector2 GetSize() => new(UiConstants.StatusBarExtents.Width, UiConstants.StatusBarExtents.Height);

    int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func, bool trimOverlap)
    {
        int maxOrder = order;
        if (!_sprite.IsActive)
            return maxOrder;

        maxOrder = Math.Max(maxOrder, func(_sprite, extents, order + 1, context));
        if (!_hoverTextContainer.IsActive)
            return maxOrder;

        maxOrder = Math.Max(maxOrder, func(_hoverTextContainer, extents, order + 2, context));
        maxOrder = Math.Max(maxOrder, func(_descriptionTextContainer, extents, order + 2, context));

        var party = TryResolve<IParty>();
        if (party == null)
            return maxOrder;

        for (int i = 0; i < _portraits.Length; i++)
        {
            if (i >= party.StatusBarOrder.Count)
                break;

            var portrait = _portraits[i];
            var member = party.StatusBarOrder[i];
            var portraitExtents = new Rectangle(
                extents.X + 4 + 28 * i,
                extents.Y + 3,
                (int)portrait.GetSize().X - (trimOverlap ? 6 : 0),
                (int)portrait.GetSize().Y);

            // Make sure to break any ties between the images so
            // there's a consistent order.
            int orderBias = 2 + i;
            if (party.Leader == member)
                orderBias = 2 + SavedGame.MaxPartySize;

            maxOrder = Math.Max(maxOrder, func(portrait, portraitExtents, order + orderBias, context));
        }

        return maxOrder;
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!extents.Contains((int)context.UiPosition.X, (int)context.UiPosition.Y))
            return order;

        int maxOrder = DoLayout(extents, order, context, SelectChild, true);
        context.AddHit(order, this);
        return maxOrder;
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        // Pictures of scripts hide the party, some lie over the whole bar
        var video = TryResolve<IVideoManager>();
        bool isBarShown = video is not { HidesStatusBar: true };
        bool isPartyShown = isBarShown && video is not { HidesPortraits: true };
        Show(_sprite, isBarShown);
        Show(_hoverTextContainer, isPartyShown);
        Show(_descriptionTextContainer, isPartyShown);
        foreach (var portrait in _portraits)
            Show(portrait, isPartyShown);

        return DoLayout(extents, order, parent, RenderChildDelegate, false);

        static void Show(IComponent component, bool isShown)
        {
            if (component.IsActive != isShown)
                component.IsActive = isShown;
        }
    }
}