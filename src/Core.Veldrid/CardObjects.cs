using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using UAlbion.Api;
using Veldrid;

namespace UAlbion.Core.Veldrid;

/// <summary>
/// Everything that has been made for a graphics device: pictures, buffers, pipelines and so on. All of it has to be given back before the device goes. In this library each of them has a
/// finalizer, and if that is left with one of a device that is gone, the program ends at once, at some later collection. So whoever makes something for longer than a moment tells it here,
/// and <see cref="Release"/> is the last thing before the end of a device
/// </summary>
public static class CardObjects
{
    sealed class Made
    {
        public Lock SyncRoot { get; } = new();
        public List<WeakReference<IDisposable>> Objects { get; set; } = []; // Weak: this list is no reason to keep something
        public int NextLook { get; set; } = 256;
    }

    static readonly ConditionalWeakTable<ResourceFactory, Made> Devices = [];

    /// <summary>For tests</summary>
    internal static event Action<ResourceFactory, IDisposable> IsMade;

    public static T Track<T>(ResourceFactory factory, T made) where T : class, IDisposable
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(made);
        ApiUtil.Assert(!IsGone(made), $"CardObjects doesn't know what a {made.GetType().Name} is, or it is gone already"); // Seen with the first one, and never a reason to end a game
        var device = Devices.GetOrCreateValue(factory);
        lock (device.SyncRoot)
        {
            device.Objects.Add(new WeakReference<IDisposable>(made));
            if (device.Objects.Count >= device.NextLook)
            {
                device.Objects = device.Objects.Where(x => x.TryGetTarget(out var y) && !IsGone(y)).ToList();
                device.NextLook = Math.Max(256, device.Objects.Count * 2);
            }
        }

        IsMade?.Invoke(factory, made);
        return made;
    }

    internal static bool IsGone(IDisposable x) => x switch
    {
        Texture y => y.IsDisposed,
        DeviceBuffer y => y.IsDisposed,
        ResourceSet y => y.IsDisposed,
        ResourceLayout y => y.IsDisposed,
        Pipeline y => y.IsDisposed,
        Shader y => y.IsDisposed,
        Sampler y => y.IsDisposed,
        Framebuffer y => y.IsDisposed,
        CommandList y => y.IsDisposed,
        Fence y => y.IsDisposed,
        _ => true // Nobody can tell, so its owner has to see to it alone
    };

    /// <summary>To be called when everybody has given back what he has, and the device is still there</summary>
    /// <returns>What somebody still had. There should be none</returns>
    public static List<string> Release(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var left = ReleaseHeld(device.ResourceFactory);
        GC.Collect(); // What nobody has any more is given back by its finalizer. That has to happen now
        GC.WaitForPendingFinalizers();
        device.WaitForIdle();
        return left;
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Nothing of it may still be in the hands of the caller when he cleans up
    static List<string> ReleaseHeld(ResourceFactory factory)
    {
        var result = new List<string>();
        if (!Devices.TryGetValue(factory, out var made))
            return result;

        lock (made.SyncRoot)
        {
            foreach (var reference in made.Objects)
            {
                if (!reference.TryGetTarget(out var x) || IsGone(x))
                    continue;

                result.Add($"{x.GetType().Name} {(x as DeviceResource)?.Name}");
                x.Dispose();
            }

            made.Objects.Clear();
        }

        return result;
    }
}
