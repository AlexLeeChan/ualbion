using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using Xunit;

namespace UAlbion.Core.Tests;

public class ConsoleReaderTests
{
    /// <summary>What was typed, and then the end. As a program has it that was started without a console</summary>
    sealed class Input(params string[] lines) : TextReader
    {
        int _next;
        public int Asked { get; private set; }
        public override string ReadLine()
        {
            Asked++;
            return _next < lines.Length ? lines[_next++] : null;
        }
    }

    sealed class Log : Component, ILogExchange
    {
        public List<IEvent> Events { get; } = [];
        public void EnqueueEvent(IEvent e) { lock (Events) Events.Add(e); }
        public event EventHandler<LogEventArgs> Log_;
        event EventHandler<LogEventArgs> ILogExchange.Log { add => Log_ += value; remove => Log_ -= value; }
    }

    /// <summary>It asked for the next line again and again, and one processor of the PC had nothing else to do any more</summary>
    [Fact]
    public void WithoutAConsoleNobodyAsksAgain()
    {
        var input = new Input();
        new EventExchange().Register<ILogExchange>(new Log()).Attach(new StdioConsoleReader(input));
        Thread.Sleep(300);
        Assert.Equal(1, input.Asked);
    }

    [Fact]
    public void LinesAreReadUntilTheEnd()
    {
        Event.AddEventsFromAssembly(typeof(QuitEvent).Assembly);
        var log = new Log();
        var input = new Input("", "e:gc", "e:gc");
        new EventExchange().Register<ILogExchange>(log).Attach(new StdioConsoleReader(input));
        for (int i = 0; i < 100 && input.Asked < 4; i++) Thread.Sleep(20);
        Thread.Sleep(100);
        Assert.Equal(4, input.Asked);
        Assert.Equal(2, log.Events.Count);
    }
}
