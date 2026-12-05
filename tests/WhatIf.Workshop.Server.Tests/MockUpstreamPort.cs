using System.Net;
using System.Net.Sockets;

internal static class MockUpstreamPort
{
    public const int MaxStartAttempts = 8;

    public static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// Starts an <see cref="HttpListener"/> on <c>http://127.0.0.1:{initialPort}/</c>, retrying with
    /// a new ephemeral TCP port on <see cref="HttpListenerException"/> to avoid TOCTOU races between
    /// <see cref="GetFreeTcpPort"/> and <see cref="HttpListener.Start"/>.
    /// </summary>
    public static (HttpListener Listener, string BaseUrl) StartListener(int initialPort)
    {
        int port = initialPort;
        for (int attempt = 0; ; attempt++)
        {
            var listener = new HttpListener();
            string baseUrl = $"http://127.0.0.1:{port}";
            listener.Prefixes.Add(baseUrl + "/");
            try
            {
                listener.Start();
                return (listener, baseUrl);
            }
            catch (HttpListenerException) when (attempt < MaxStartAttempts)
            {
                try { listener.Close(); } catch { }
                port = GetFreeTcpPort();
            }
            catch
            {
                try { listener.Close(); } catch { }
                throw;
            }
        }
    }
}
