using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace GrannyMP
{
    /// <summary>
    /// One TCP connection (either a client accepted by the host, or the host
    /// connection owned by a client). Messages are UTF-8 lines terminated by
    /// '\n'. All socket reads happen on a background thread into a thread-safe
    /// inbox queue; the game thread drains the queue in NetManager.Update().
    /// Sending is thread-safe.
    ///
    /// NOTE on ZeroTier: this transport does not care about ZeroTier at all.
    /// ZeroTier simply puts every phone/PC on the same virtual LAN, so the
    /// host's ZeroTier IP behaves like any other LAN IP (e.g. 192.168.192.x
    /// or 10.x.x.x). Clients connect to "<host ZeroTier IP>:7777".
    /// </summary>
    public class NetConnection
    {
        public TcpClient Client;
        public string RemoteAddress;
        public bool Closed;
        public readonly ConcurrentQueue<string> Inbox = new ConcurrentQueue<string>();

        private StreamReader reader;
        private StreamWriter writer;
        private readonly object sendLock = new object();
        private Thread readThread;
        private volatile bool stopRequested;

        public void Init(TcpClient tcpClient)
        {
            Client = tcpClient;
            try { Client.NoDelay = true; } catch (Exception) { }
            try { Client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch (Exception) { }
            RemoteAddress = "";
            try
            {
                object ep = Client.Client.RemoteEndPoint;
                if (ep != null) RemoteAddress = ep.ToString();
            }
            catch (Exception) { }

            NetworkStream stream = Client.GetStream();
            reader = new StreamReader(stream, Encoding.UTF8);
            writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.NewLine = "\n";
            writer.AutoFlush = false;

            readThread = new Thread(ReadLoop);
            readThread.IsBackground = true;
            readThread.Name = "GrannyMP-Read";
            readThread.Start();
        }

        private void ReadLoop()
        {
            try
            {
                while (!stopRequested)
                {
                    string line = reader.ReadLine();
                    if (line == null) break;
                    if (line.Length == 0) continue;
                    Inbox.Enqueue(line);
                }
            }
            catch (Exception)
            {
                // Socket closed / reset - treated below as disconnect.
            }
            Closed = true;
        }

        public bool SendLine(string line)
        {
            if (Closed || Client == null || !Client.Connected) return false;
            try
            {
                lock (sendLock)
                {
                    writer.WriteLine(line);
                    writer.Flush();
                }
                return true;
            }
            catch (Exception)
            {
                Closed = true;
                return false;
            }
        }

        public void Close()
        {
            stopRequested = true;
            Closed = true;
            try { if (reader != null) reader.Dispose(); } catch (Exception) { }
            try { if (writer != null) writer.Dispose(); } catch (Exception) { }
            try { if (Client != null) Client.Close(); } catch (Exception) { }
        }
    }

    /// <summary>Listening host socket. Tries the requested port, then port+1 .. port+9.</summary>
    public class NetHostTransport
    {
        public readonly List<NetConnection> Connections = new List<NetConnection>();
        public int BoundPort = -1;
        public bool Listening;

        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool stopRequested;
        private readonly object connsLock = new object();

        public Action<NetConnection> OnAccept;

        public bool Start(int preferredPort)
        {
            stopRequested = false;
            for (int port = preferredPort; port < preferredPort + 10; port++)
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, port);
                    listener.Start();
                    BoundPort = port;
                    break;
                }
                catch (Exception)
                {
                    listener = null;
                }
            }
            if (listener == null) return false;

            Listening = true;
            acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Name = "GrannyMP-Accept";
            acceptThread.Start();
            return true;
        }

        private void AcceptLoop()
        {
            try
            {
                while (!stopRequested)
                {
                    if (!listener.Server.IsBound) break;
                    TcpClient tcp = listener.AcceptTcpClient();
                    NetConnection conn = new NetConnection();
                    conn.Init(tcp);
                    lock (connsLock) { Connections.Add(conn); }
                    Action<NetConnection> cb = OnAccept;
                    if (cb != null) cb(conn);
                }
            }
            catch (Exception)
            {
                // Listener stopped - normal shutdown path.
            }
        }

        public void Remove(NetConnection conn)
        {
            lock (connsLock) { Connections.Remove(conn); }
        }

        public List<NetConnection> SnapshotConnections()
        {
            lock (connsLock) { return new List<NetConnection>(Connections); }
        }

        public void Stop()
        {
            stopRequested = true;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            List<NetConnection> copy = SnapshotConnections();
            foreach (NetConnection c in copy) c.Close();
            lock (connsLock) { Connections.Clear(); }
            Listening = false;
            BoundPort = -1;
        }
    }

    /// <summary>Helpers for the text wire protocol.</summary>
    public static class MpMsg
    {
        public const char Sep = '|';

        public static string Join(params string[] fields)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0) sb.Append(Sep);
                string f = fields[i];
                if (f == null) continue;
                // Chat text / names must never break the line protocol.
                for (int j = 0; j < f.Length; j++)
                {
                    char c = f[j];
                    if (c == Sep || c == '\n' || c == '\r') sb.Append(' ');
                    else sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static string[] Split(string line)
        {
            return line.Split(Sep);
        }

        public static bool TryInt(string s, out int v)
        {
            return int.TryParse(s, out v);
        }

        public static bool TryFloat(string s, out float v)
        {
            // Always parse invariantly: phones may use a comma decimal separator.
            return float.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v);
        }

        public static string F(float v)
        {
            return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string SanitizeName(string s, string fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            s = s.Trim();
            if (s.Length > 18) s = s.Substring(0, 18);
            s = s.Replace("|", " ").Replace("\n", " ").Replace("\r", " ");
            if (s.Length == 0) return fallback;
            return s;
        }
    }
}
