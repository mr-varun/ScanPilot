using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using ScanPilot.TwainProtocol;

namespace ScanPilot.TwainWorker
{
    /// <summary>
    /// Reads one <see cref="TwainRequest"/> (JSON line) from stdin, answers with <see cref="TwainMessage"/>
    /// JSON lines on stdout, ends with a "done" message. Exit code 0 = ok, 2 = error reported, 3 = crash.
    /// </summary>
    internal static class Program
    {
        internal static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault,
        };

        [STAThread]
        private static int Main()
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);
            var output = new MessageWriter(Console.Out);

            try
            {
                // Some callers (e.g. PowerShell pipes) prepend a UTF-8 byte-order mark.
                var line = Console.In.ReadLine()?.TrimStart('﻿', 'ï', '»', '¿');
                if (string.IsNullOrWhiteSpace(line))
                {
                    output.Error("No request received.", null);
                    return 2;
                }

                var request = JsonSerializer.Deserialize<TwainRequest>(line!, Json) ?? new TwainRequest();
                var cancel = new CancellationTokenSource();
                StartCancelListener(cancel);

                IHost host = Environment.GetEnvironmentVariable("SCANPILOT_TWAIN_FAKE") == "1"
                    ? new FakeTwainHost(output)
                    : new RealTwainHost(output);

                var ok = host.Run(request, cancel.Token);
                output.Done();
                return ok ? 0 : 2;
            }
            catch (Exception ex)
            {
                output.Error("The TWAIN helper failed: " + ex.Message, null);
                output.Log(ex.ToString());
                output.Done();
                return 3;
            }
        }

        /// <summary>After the request, any "cancel" line on stdin (or stdin closing) cancels the job.</summary>
        private static void StartCancelListener(CancellationTokenSource cancel)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    string? line;
                    while ((line = Console.In.ReadLine()) != null)
                    {
                        if (line.Trim() == TwainRequest.CancelLine)
                        {
                            cancel.Cancel();
                            return;
                        }
                    }

                    cancel.Cancel(); // the app went away
                }
                catch (IOException)
                {
                    cancel.Cancel();
                }
            })
            { IsBackground = true, Name = "stdin" };
            thread.Start();
        }
    }

    internal interface IHost
    {
        bool Run(TwainRequest request, CancellationToken cancel);
    }

    /// <summary>Thread-safe JSON-lines writer (TWAIN events arrive on the message-loop thread).</summary>
    internal sealed class MessageWriter
    {
        private readonly TextWriter _out;
        private readonly object _gate = new object();

        public MessageWriter(TextWriter output) => _out = output;

        public void Write(TwainMessage message)
        {
            var json = JsonSerializer.Serialize(message, Program.Json);
            lock (_gate)
            {
                _out.WriteLine(json);
                _out.Flush();
            }
        }

        public void Log(string text) => Write(new TwainMessage { Type = TwainMessage.Log, Message = text });

        public void Error(string text, string? code) => Write(new TwainMessage { Type = TwainMessage.Error, Message = text, Code = code });

        public void Done() => Write(new TwainMessage { Type = TwainMessage.Done });
    }
}
