using System;
using System.Reflection;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.Veldrid;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The small pictures of saved games</summary>
[Collection(GameDataCollection.Name)]
public class SaveThumbnailTests
{
    /// <summary>Reading the picture back from the card takes as long as two frames or more</summary>
    public class Card : DispatchProxy
    {
        public int Readings { get; set; }
        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            if (targetMethod?.Name == nameof(IVeldridEngine.CaptureSwapchain))
                Readings++;
            return targetMethod?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }

    [GameDataFact]
    public void ThePictureIsOnlyReadWhenItIsNeeded()
    {
        var game = new HeadlessGame(true);
        var engine = DispatchProxy.Create<IVeldridEngine, Card>();
        game.Exchange.Register(typeof(IVeldridEngine), engine, false);
        game.Exchange.Attach(new SaveThumbnailManager());
        var card = (Card)(object)engine;
        void Draw(int count)
        {
            for (int i = 0; i < count; i++)
            {
                game.Exchange.Raise(new EngineUpdateEvent(0.1f), null);
                game.Exchange.Raise(new PreSwapBuffersEvent(), null);
            }
        }

        foreach (var place in (string[])["Map.Nakiridaani 120 120", "Map.Jirinaar 45 44"])
        {
            game.Do("new_game " + place);
            Draw(1);
            card.Readings = 0;
            Draw(200); // 20 seconds on the map
            Assert.Equal(0, card.Readings);

            game.Exchange.Raise(new SaveGameEvent(98, "test"), null); // The picture of now and not an older one
            Assert.Equal(1, card.Readings);
            card.Readings = 0;
            Draw(1);

            game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);
            Assert.Equal(1, card.Readings); // The map is still there
            Draw(50);
            game.Exchange.Raise(new PopSceneEvent(), null);
            Assert.Equal(1, card.Readings); // The menu isn't wanted
            game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);
            Assert.Equal(1, card.Readings); // Nothing of the map was drawn in between
            game.Exchange.Raise(new PopSceneEvent(), null);
        }
    }
}
