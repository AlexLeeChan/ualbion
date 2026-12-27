using System;
using System.IO;
using System.Threading.Tasks;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Core;

public class StdioConsoleReader : Component
{
    readonly TextReader _input;
    bool _done;

    /// <param name="input">The console if there is none given</param>
    public StdioConsoleReader(TextReader input = null)
    {
        _input = input;
        On<QuitEvent>(_ => IsActive = false);
    }

    protected override void Subscribed()
    {
        _done = false;
        Task.Run(ConsoleReaderThread);
    }

    protected override void Unsubscribed()
    {
        _done = true;
    }

    void ConsoleReaderThread()
    {
        var logExchange = Resolve<ILogExchange>();
        do
        {
            var command = (_input ?? Console.In).ReadLine();
            if (command == null) // There is no console, or it has come to its end. It would say so again at once, for ever
                return;

            if (string.IsNullOrWhiteSpace(command))
                continue;

            var @event = Event.Parse(command, out var error);
            if (@event != null)
                logExchange.EnqueueEvent(@event);
            else
                Console.WriteLine("Unknown event \"{0}\": {1}", command, error);
        } while (!_done);
    }
}