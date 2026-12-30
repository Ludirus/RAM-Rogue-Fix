using BrightIdeasSoftware;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    public class UserBubbleRenderer : BaseRenderer
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly SemaphoreSlim Requests = new SemaphoreSlim(4);
        private readonly Dictionary<long, Bitmap> Images = new Dictionary<long, Bitmap>();
        private readonly Dictionary<long, DateTime> Requested = new Dictionary<long, DateTime>();

        public override void Render(Graphics g, Rectangle r)
        {
            base.Render(g, r);

            if (AccountManager.General.Get<bool>("DisableImages")) return;
            if (!(RowObject is Account account) || account.UserID <= 0) return;

            long id = account.UserID;
            if (!Images.TryGetValue(id, out Bitmap image) &&
                (!Requested.TryGetValue(id, out DateTime last) || DateTime.UtcNow - last > TimeSpan.FromMinutes(2)))
            {
                Requested[id] = DateTime.UtcNow;
                LoadImage(id);
            }

            int size = Math.Min(r.Height - 2, Math.Min(r.Width - 2, (int)(22 * Program.Scale)));
            if (size < 4) return;

            Rectangle bounds = new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath circle = new GraphicsPath())
                {
                    circle.AddEllipse(bounds);
                    g.SetClip(circle, CombineMode.Intersect);
                    using (Brush background = new SolidBrush(Color.FromArgb(110, 110, 110)))
                        g.FillEllipse(background, bounds);

                    if (image != null)
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(image, bounds);
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private async void LoadImage(long id)
        {
            await Requests.WaitAsync();
            try
            {
                string json = await Client.GetStringAsync($"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={id}&size=48x48&format=Png&isCircular=true");
                JToken entry = JObject.Parse(json)["data"]?.First;
                string url = entry?["imageUrl"]?.Value<string>();
                if (entry?["state"]?.Value<string>() != "Completed" || !Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps)
                    return;

                byte[] bytes = await Client.GetByteArrayAsync(uri);
                using (MemoryStream stream = new MemoryStream(bytes))
                using (Image image = Image.FromStream(stream))
                    Images[id] = new Bitmap(image);

                Control view = AccountManager.Instance?.AccountsView;
                if (view != null && !view.IsDisposed && view.IsHandleCreated)
                    view.Invalidate();
            }
            catch (Exception)
            {
            }
            finally
            {
                Requests.Release();
            }
        }
    }
}
