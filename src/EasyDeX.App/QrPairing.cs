using QRCoder;
using System.Windows.Media.Imaging;

namespace EasyDeX;

public partial class MainWindow
{
    CancellationTokenSource? qrSession;
    int toastVersion;

    void DismissPairToast(object sender, RoutedEventArgs e) => PairToast.Visibility = Visibility.Collapsed;

    void PairingComplete(bool connected)
    {
        if (Token.IsCancellationRequested) return;
        Navigate("Home");
        _ = Guard(Refresh);
        PairDetail.Text = connected ? "Your phone is connected over Wi-Fi." :
            "If your phone doesn’t appear, enter the Wireless debugging address and port in Connect.";
        PairToast.Visibility = Visibility.Visible;
        var version = ++toastVersion;
        _ = Guard(async () =>
        {
            await Task.Delay(connected ? 4500 : 8000, Token);
            if (version == toastVersion) PairToast.Visibility = Visibility.Collapsed;
        });
    }

    Border QrCard(Action<string?>? onPaired = null)
    {
        var image = new Image { Width = 212, Height = 212, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var status = Text("Join the same Wi-Fi network. On your phone, open Developer options → Wireless debugging → Pair device with QR code.", 14, muted);
        var cancel = Btn("Cancel", () => qrSession?.Cancel());
        cancel.Visibility = Visibility.Collapsed;
        var generate = RunBtn("Show QR code", async () =>
        {
            using var scope = CancellationTokenSource.CreateLinkedTokenSource(Token);
            scope.CancelAfter(TimeSpan.FromMinutes(2));
            qrSession = scope;
            var ct = scope.Token;
            bool paired = false;
            try
            {
                var request = new Pairing();
                using var qr = QRCodeGenerator.GenerateQrCode(request.Payload, QRCodeGenerator.ECCLevel.M);
                using var encoder = new PngByteQRCode(qr);
                using var png = new MemoryStream(encoder.GetGraphic(8));
                image.Source = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                image.Visibility = cancel.Visibility = Visibility.Visible;
                status.Text = "Scan with Wireless debugging → Pair device with QR code. Expires in two minutes.";
                string? endpoint;
                while ((endpoint = request.FindPairingEndpoint(await adb.Run(["mdns", "services"], ct))) == null)
                    await Task.Delay(1200, ct);
                image.Visibility = Visibility.Collapsed;
                status.Text = "Phone discovered. Pairing…";
                var result = await adb.Run(["pair", endpoint], ct, 45, request.Password);
                if (!result.Contains("Successfully paired"))
                    throw new IOException("Pairing was not confirmed.");
                paired = true;
                status.Text = "Paired. Looking for the connection port…";
                for (int i = 0; i < 8; i++)
                {
                    var address = Pairing.FindConnection(await adb.Run(["mdns", "services"], ct), endpoint, result);
                    if (address != null)
                    {
                        var reply = await adb.Run(["connect", address], ct);
                        if (reply.StartsWith("connected to") || reply.StartsWith("already connected"))
                        {
                            if (onPaired != null) onPaired(address);
                            else
                            {
                                prefs.LastEndpoint = address;
                                Save();
                                PairingComplete(true);
                            }
                            return;
                        }
                    }
                    await Task.Delay(1000, ct);
                }
                if (onPaired != null) onPaired(null);
                else PairingComplete(false);
            }
            catch (OperationCanceledException)
            {
                status.Text = "QR session ended. Generate a new code or use manual pairing.";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                if (paired && !ct.IsCancellationRequested)
                {
                    if (onPaired != null) onPaired(null);
                    else PairingComplete(false);
                }
                else status.Text = "QR pairing unavailable. Check that the network allows mDNS, or use the six-digit code below.";
            }
            finally
            {
                image.Source = null;
                image.Visibility = cancel.Visibility = Visibility.Collapsed;
                if (qrSession == scope) qrSession = null;
            }
        }, true);
        return Card(Text("Wi-Fi   /   Quick pair", 17, ink, true), status, image, Row(generate, cancel));
    }
}
