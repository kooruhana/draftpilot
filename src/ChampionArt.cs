using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Resources;

namespace DraftPilot
{
    internal sealed class ChampionArt : IDisposable
    {
        private readonly ResourceManager resources = new ResourceManager("DraftPilot.ChampionArt", Assembly.GetExecutingAssembly());
        private readonly Dictionary<string, Bitmap> faces = new Dictionary<string, Bitmap>();
        private string bannerId;
        private Bitmap banner;

        private Bitmap Read(string key)
        {
            var bytes = resources.GetObject(key) as byte[];
            if (bytes == null) return null;
            using (var stream = new MemoryStream(bytes, false))
            using (var image = Image.FromStream(stream))
                return new Bitmap(image);
        }

        public Bitmap Face(string id)
        {
            Bitmap image;
            if (!faces.TryGetValue(id, out image)) faces[id] = image = Read("face" + id);
            return image;
        }

        public Bitmap Banner(string id)
        {
            if (bannerId == id) return banner;
            if (banner != null) banner.Dispose();
            banner = Read("banner" + id);
            bannerId = id;
            return banner;
        }

        public void Dispose()
        {
            if (banner != null) banner.Dispose();
            foreach (var face in faces.Values) if (face != null) face.Dispose();
            resources.ReleaseAllResources();
        }
    }
}
