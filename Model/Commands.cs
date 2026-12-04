using PersonalApps;
using System.IO.Pipes;
using System.Text;
using Microsoft.UI.Dispatching;

namespace Launchpad.Model;

/// <summary>
/// Messages from a second start of Launchpad.exe (the jump list's Settings, Explorer's Add to
/// Launchpad), read from a pipe only this user can open. Its thread sleeps until one arrives.
/// </summary>
internal static class Commands
{
    public static void Listen(string pipeName, DispatcherQueue ui, Action<string, string> run)
    {
        Thread thread = new(() =>
        {
            while (true)
            {
                try
                {
                    using NamedPipeServerStream pipe = new(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    pipe.WaitForConnection();
                    using MemoryStream read = new();
                    pipe.CopyTo(read);
                    string message = Encoding.UTF8.GetString(read.ToArray());
                    int split = message.IndexOf('\n');
                    if (split > 0) ui.Post(() => run(message[..split], message[(split + 1)..]));
                }
                catch (Exception e)
                {
                    PersonalApps.ThisApp.Log($"commands: {e.Message}");
                    Thread.Sleep(1000);
                }
            }
        }) { IsBackground = true, Name = "commands" };
        thread.Start();
    }
}
