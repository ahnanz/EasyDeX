using QRCoder;
using System.Windows.Media.Imaging;

namespace EasyDeX;

public partial class MainWindow
{
    CancellationTokenSource? qrSession;

    Border QrCard()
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
                status.Text = "Paired. Looking for the connection port…";
                for (int i = 0; i < 8; i++)
                {
                    var address = Pairing.FindConnection(await adb.Run(["mdns", "services"], ct), endpoint, result);
                    if (address != null)
                    {
                        var reply = await adb.Run(["connect", address], ct);
                        if (reply.StartsWith("connected to") || reply.StartsWith("already connected"))
                        {
                            prefs.LastEndpoint = address;
                            Save();
                            Notify("Wireless pairing complete.");
                            status.Text = "Connected. Select your phone in the device list.";
                            await Refresh();
                            return;
                        }
                    }
                    await Task.Delay(1000, ct);
                }
                status.Text = "Paired. Check the device selector or enter the connection address below.";
            }
            catch (OperationCanceledException)
            {
                status.Text = "QR session ended. Generate a new code or use manual pairing.";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                status.Text = "QR pairing unavailable. Check that the network allows mDNS, or use the six-digit code below.";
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
