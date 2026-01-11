using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ChatClientWpf
{
    public partial class MainWindow : Window
    {
        private enum MsgType : byte { Text = 1, Image = 2, Gif = 3 }

        private Socket? _socket;
        private Thread? _recvThread;

        private readonly ObservableCollection<ChatMessage> _messages = new();

        private const string Placeholder = "Type a message... (emoji ok 😄)";
        private volatile bool _isDisconnecting = false;

        public MainWindow()
        {
            InitializeComponent();

            lstChat.ItemsSource = _messages;
            _messages.CollectionChanged += Messages_CollectionChanged;

            txtMsg.Text = Placeholder;
            txtMsg.GotFocus += (_, __) =>
            {
                if (txtMsg.Text == Placeholder) txtMsg.Clear();
            };
            txtMsg.LostFocus += (_, __) =>
            {
                if (string.IsNullOrWhiteSpace(txtMsg.Text)) txtMsg.Text = Placeholder;
            };
        }

        private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_messages.Count == 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                lstChat.ScrollIntoView(_messages[^1]);
            }));
        }

        private void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string host = txtHost.Text.Trim();
                if (!int.TryParse(txtPort.Text.Trim(), out int port))
                {
                    MessageBox.Show("Port is invalid!");
                    return;
                }

                string name = txtName.Text.Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    MessageBox.Show("Username is required!");
                    return;
                }

                _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                _socket.Connect(new IPEndPoint(IPAddress.Parse(host), port));

                _messages.Add(new ChatMessage
                {
                    Sender = "SYSTEM",
                    Type = "Text",
                    Text = $"Connected to {host}:{port}",
                    IsMine = false
                });

                txtStatus.Text = "Connected";

                btnConnect.IsEnabled = false;
                btnDisconnect.IsEnabled = true;

                txtMsg.IsEnabled = true;
                btnSendText.IsEnabled = true;
                btnSendImage.IsEnabled = true;
                btnSendGif.IsEnabled = true;
                btnEmoji.IsEnabled = true;

                _recvThread = new Thread(ReceiveLoop) { IsBackground = true };
                _recvThread.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Connect failed: " + ex.Message);
            }
        }

        private void btnDisconnect_Click(object sender, RoutedEventArgs e) => Disconnect();

        private void Disconnect()
        {
            if (_isDisconnecting) return;
            _isDisconnecting = true;

            try { _socket?.Shutdown(SocketShutdown.Both); } catch { }
            try { _socket?.Close(); } catch { }

            _socket = null;

            btnConnect.IsEnabled = true;
            btnDisconnect.IsEnabled = false;

            txtMsg.IsEnabled = false;
            btnSendText.IsEnabled = false;
            btnSendImage.IsEnabled = false;
            btnSendGif.IsEnabled = false;
            btnEmoji.IsEnabled = false;

            txtStatus.Text = "Ready";

            _messages.Add(new ChatMessage
            {
                Sender = "SYSTEM",
                Type = "Text",
                Text = "Disconnected.",
                IsMine = false
            });

            txtMsg.Text = Placeholder;

            _isDisconnecting = false;
        }

        private void ReceiveLoop()
        {
            try
            {
                while (_socket != null)
                {
                    byte[]? lenBuf = RecvAll(_socket, 4);
                    if (lenBuf == null) break;

                    int length = BitConverter.ToInt32(lenBuf, 0);
                    if (length <= 0) break;

                    byte[]? payload = RecvAll(_socket, length);
                    if (payload == null) break;

                    HandleIncoming(payload);
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    _messages.Add(new ChatMessage
                    {
                        Sender = "SYSTEM",
                        Type = "Text",
                        Text = "Receive error: " + ex.Message,
                        IsMine = false
                    });
                });
            }
            finally
            {
                Dispatcher.Invoke(() =>
                {
                    if (_socket != null) Disconnect();
                });
            }
        }

        private void HandleIncoming(byte[] payload)
        {
            // payload = [Type][SenderLen][Sender][DataLen][Data]
            int idx = 0;

            MsgType type = (MsgType)payload[idx];
            idx += 1;

            int senderLen = BitConverter.ToInt32(payload, idx);
            idx += 4;

            string sender = Encoding.UTF8.GetString(payload, idx, senderLen);
            idx += senderLen;

            int dataLen = BitConverter.ToInt32(payload, idx);
            idx += 4;

            byte[] data = new byte[dataLen];
            Buffer.BlockCopy(payload, idx, data, 0, dataLen);

            Dispatcher.Invoke(() =>
            {
                string myName = txtName.Text.Trim();
                bool isMine = string.Equals(sender, myName, StringComparison.OrdinalIgnoreCase);

                if (type == MsgType.Text)
                {
                    string text = Encoding.UTF8.GetString(data);

                    _messages.Add(new ChatMessage
                    {
                        Sender = sender,
                        Type = "Text",
                        Text = text,
                        IsMine = isMine
                    });
                    return;
                }

                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "ChatDownloads");
                Directory.CreateDirectory(folder);

                string ext = (type == MsgType.Gif) ? ".gif" : DetectImageExtension(data);
                string fileName = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{ext}";
                string fullPath = Path.Combine(folder, fileName);

                File.WriteAllBytes(fullPath, data);

                _messages.Add(new ChatMessage
                {
                    Sender = sender,
                    Type = (type == MsgType.Image ? "Image" : "Gif"),
                    FilePath = fullPath,
                    IsMine = isMine
                });
            });
        }

        private void btnSendText_Click(object sender, RoutedEventArgs e) => SendText();

        private void txtMsg_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SendText();
            }
        }

        // Emoji is Unicode -> send like normal text
        private void SendText()
        {
            if (_socket == null) return;

            string name = txtName.Text.Trim();
            string text = txtMsg.Text.Trim();

            if (string.IsNullOrWhiteSpace(text) || text == Placeholder) return;

            byte[] data = Encoding.UTF8.GetBytes(text);
            SendFrame(MsgType.Text, name, data);

            txtMsg.Clear();
            txtMsg.Focus();
        }

        private void btnSendImage_Click(object sender, RoutedEventArgs e)
            => SendFile(MsgType.Image, "Image files|*.png;*.jpg;*.jpeg");

        private void btnSendGif_Click(object sender, RoutedEventArgs e)
            => SendFile(MsgType.Gif, "GIF files|*.gif");

        private void SendFile(MsgType type, string filter)
        {
            if (_socket == null) return;

            var dlg = new OpenFileDialog { Filter = filter };
            if (dlg.ShowDialog() != true) return;

            byte[] fileBytes = File.ReadAllBytes(dlg.FileName);

            // demo safe limit 2MB
            if (fileBytes.Length > 2 * 1024 * 1024)
            {
                MessageBox.Show("File too large (>2MB).");
                return;
            }

            string name = txtName.Text.Trim();
            SendFrame(type, name, fileBytes);
        }

        private void SendFrame(MsgType type, string sender, byte[] data)
        {
            if (_socket == null) return;

            byte[] senderBytes = Encoding.UTF8.GetBytes(sender);
            byte[] payload;

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)type);
                bw.Write(senderBytes.Length);
                bw.Write(senderBytes);
                bw.Write(data.Length);
                bw.Write(data);
                payload = ms.ToArray();
            }

            byte[] lenBuf = BitConverter.GetBytes(payload.Length);
            SendAll(_socket, lenBuf);
            SendAll(_socket, payload);
        }

        private static void SendAll(Socket s, byte[] data)
        {
            int sent = 0;
            while (sent < data.Length)
            {
                int n = s.Send(data, sent, data.Length - sent, SocketFlags.None);
                if (n <= 0) throw new IOException("Send failed");
                sent += n;
            }
        }

        private static byte[]? RecvAll(Socket s, int size)
        {
            byte[] buffer = new byte[size];
            int received = 0;

            while (received < size)
            {
                int n = s.Receive(buffer, received, size - received, SocketFlags.None);
                if (n <= 0) return null;
                received += n;
            }

            return buffer;
        }

        private static string DetectImageExtension(byte[] bytes)
        {
            // PNG
            if (bytes.Length >= 8 &&
                bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return ".png";

            // JPG
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return ".jpg";

            // GIF
            if (bytes.Length >= 4 &&
                bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8')
                return ".gif";

            return ".bin";
        }

        private void lstChat_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lstChat.SelectedItem is not ChatMessage msg) return;
            if (string.IsNullOrWhiteSpace(msg.FilePath)) return;
            if (!File.Exists(msg.FilePath)) return;

            try
            {
                Process.Start(new ProcessStartInfo(msg.FilePath) { UseShellExecute = true });
            }
            catch { }
        }

        // ===== Emoji button =====
        private void btnEmoji_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();

            string[] emojis =
            {
                "😄","😂","🥹","😍","😘","😎","😡","😭","👍","🙏","🔥","🎉","💯","❤️","🤝","🤔","😴","😋","😆","😅"
            };

            foreach (var em in emojis)
            {
                var item = new MenuItem();
                item.Header = new Emoji.Wpf.TextBlock { Text = em, FontSize = 18 };
                item.Click += (_, __) => InsertEmoji(em);
                menu.Items.Add(item);
            }

            btnEmoji.ContextMenu = menu;
            menu.PlacementTarget = btnEmoji;
            menu.IsOpen = true;
        }

        private void InsertEmoji(string emoji)
        {
            if (!txtMsg.IsEnabled) return;

            if (txtMsg.Text == Placeholder)
                txtMsg.Clear();

            int caret = txtMsg.CaretIndex;
            txtMsg.Text = txtMsg.Text.Insert(caret, emoji);
            txtMsg.CaretIndex = caret + emoji.Length;
            txtMsg.Focus();
        }

        protected override void OnClosed(EventArgs e)
        {
            Disconnect();
            base.OnClosed(e);
        }

        private void txtMsg_TextChanged(object sender, TextChangedEventArgs e)
        {

        }
    }
}
