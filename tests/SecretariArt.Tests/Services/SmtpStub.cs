using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SecretariArt.Tests.Services;

// A tiny SMTP server on a free loopback port, enough for MailKit to deliver to (EHLO, AUTH PLAIN, MAIL, RCPT, DATA,
// QUIT): SmtpEmailSender is tested against a real socket conversation without any network or provider.
// RefuseRecipients answers RCPT as a strict provider does, quoting the address back.
public sealed class SmtpStub : IAsyncDisposable
{
    public record Delivery(string MailFrom, List<string> Recipients, string Data, string? Credentials);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Delivery> _received = [];
    private readonly Task _loop;

    public SmtpStub()
    {
        _listener.Start();
        _loop = Task.Run(AcceptAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public bool RefuseRecipients { get; init; }

    public List<Delivery> Received
    {
        get { lock (_received) return [.. _received]; }
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            using (client)
            {
                try
                {
                    await ConverseAsync(client.GetStream());
                }
                catch (IOException)
                {
                    // The client hung up.
                }
            }
        }
    }

    private async Task ConverseAsync(NetworkStream stream)
    {
        var reader = new StreamReader(stream, new UTF8Encoding(false));
        var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 stub.test ESMTP");
        string? from = null, credentials = null;
        List<string> recipients = [];

        while (await reader.ReadLineAsync() is { } line)
        {
            string verb = line.Split(' ')[0].ToUpperInvariant();
            switch (verb)
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-stub.test");
                    await writer.WriteLineAsync("250-8BITMIME");
                    await writer.WriteLineAsync("250 AUTH PLAIN");
                    break;
                case "AUTH":
                    // "AUTH PLAIN <base64 of \0user\0password>"
                    credentials = Encoding.UTF8.GetString(Convert.FromBase64String(line.Split(' ')[2])).Replace('\0', '|');
                    await writer.WriteLineAsync("235 2.7.0 Authenticated");
                    break;
                case "MAIL":
                    from = Address(line);
                    recipients = [];
                    await writer.WriteLineAsync("250 2.1.0 OK");
                    break;
                case "RCPT":
                    if (RefuseRecipients)
                    {
                        await writer.WriteLineAsync($"550 5.1.1 <{Address(line)}>: Recipient address rejected");
                        break;
                    }
                    recipients.Add(Address(line));
                    await writer.WriteLineAsync("250 2.1.5 OK");
                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                    {
                        data.Append(dataLine.StartsWith("..") ? dataLine[1..] : dataLine).Append("\r\n");
                    }
                    lock (_received) _received.Add(new Delivery(from!, recipients, data.ToString(), credentials));
                    await writer.WriteLineAsync("250 2.0.0 Queued");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 2.0.0 Bye");
                    return;
                default:
                    // RSET, NOOP, …
                    await writer.WriteLineAsync("250 OK");
                    break;
            }
        }
    }

    private static string Address(string line) =>
        line[(line.IndexOf('<') + 1)..line.IndexOf('>')];

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _loop;
        _stop.Dispose();
    }
}
