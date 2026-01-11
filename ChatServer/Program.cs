using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

enum MsgType : byte
{
    Text = 1,
    Image = 2,
    Gif = 3
}

class Program
{
    static readonly List<Socket> Clients = new();
    static readonly object LockObj = new();

    static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        int port = 9000;
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Any, port));
        listener.Listen(50);

        Console.WriteLine($"[SERVER] Listening on port {port}...");

        while (true)
        {
            Socket client = listener.Accept();
            Console.WriteLine("[SERVER] Client connected: " + client.RemoteEndPoint);

            lock (LockObj) Clients.Add(client);

            var th = new Thread(() => HandleClient(client));
            th.IsBackground = true;
            th.Start();
        }
    }

    static void HandleClient(Socket client)
    {
        try
        {
            while (true)
            {
                // Read 4 bytes length
                byte[] lenBuf = RecvAll(client, 4);
                if (lenBuf == null) break;
                int length = BitConverter.ToInt32(lenBuf, 0);

                // Read full payload
                byte[] payload = RecvAll(client, length);
                if (payload == null) break;

                // Broadcast to all clients
                Broadcast(lenBuf, payload, except: null);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[SERVER] Error: " + ex.Message);
        }
        finally
        {
            Console.WriteLine("[SERVER] Client disconnected: " + client.RemoteEndPoint);
            lock (LockObj) Clients.Remove(client);
            try { client.Close(); } catch { }
        }
    }

    static void Broadcast(byte[] lenBuf, byte[] payload, Socket? except)
    {
        lock (LockObj)
        {
            for (int i = Clients.Count - 1; i >= 0; i--)
            {
                Socket c = Clients[i];
                if (except != null && c == except) continue;

                try
                {
                    SendAll(c, lenBuf);
                    SendAll(c, payload);
                }
                catch
                {
                    // remove dead client
                    try { c.Close(); } catch { }
                    Clients.RemoveAt(i);
                }
            }
        }
    }

    static void SendAll(Socket s, byte[] data)
    {
        int sent = 0;
        while (sent < data.Length)
        {
            int n = s.Send(data, sent, data.Length - sent, SocketFlags.None);
            if (n <= 0) throw new IOException("Send failed");
            sent += n;
        }
    }

    static byte[]? RecvAll(Socket s, int size)
    {
        byte[] buffer = new byte[size];
        int received = 0;
        while (received < size)
        {
            int n = s.Receive(buffer, received, size - received, SocketFlags.None);
            if (n <= 0) return null; // disconnected
            received += n;
        }
        return buffer;
    }
}
