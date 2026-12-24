using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using Xunit;

namespace UAlbion.Game.Tests;

public class BatchLeaseTests
{
    /// <summary>
    /// Many pictures appear and disappear all the time, as in a spell. Each has to keep its own places in the list for the
    /// graphics card. Places that had been given back more than once used to belong to several pictures.
    /// </summary>
    [Fact]
    public void PlacesAreNeverSharedTest()
    {
        var texture = new SimpleTexture<byte>(null, 1, 1);
        texture.AddRegion(0, 0, 1, 1);
        var manager = new BatchManager<SpriteKey, SpriteInfo>(static (key, f) => f.CreateSpriteBatch(key));
        new EventExchange().Attach(new MockGameFactory()).Attach(manager);

        var random = new Random(1);
        var batchKey = new SpriteKey(texture, SpriteSampler.Point, DrawLayer.Interface, 0);
        var leases = new List<(BatchLease<SpriteKey, SpriteInfo> Lease, int Id)>();
        for (int id = 1; id < 3000; id++)
        {
            if (leases.Count == 0 || random.Next(100) < 50)
            {
                var lease = manager.Borrow(batchKey, 1 + random.Next(3), this);
                for (int i = 0; i < lease.Length; i++)
                    lease.Update(i, new SpriteInfo(0, new Vector3(id, 0, 0), Vector2.One, texture.Regions[0]));
                leases.Add((lease, id));
            }
            else
            {
                int index = random.Next(leases.Count);
                leases[index].Lease.Dispose();
                leases.RemoveAt(index);
            }

            foreach (var (lease, owner) in leases)
                for (int i = 0; i < lease.Length; i++)
                    Assert.Equal(owner, lease.GetInstance(i)!.Value.Position.X);
        }
    }
}
