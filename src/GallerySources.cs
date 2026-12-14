using System;
using System.Collections.Generic;

namespace CatNest
{
    public class GalleryCustomSource
    {
        public string Name;
        public string Url;
        public string Referer;
        public int Timeout;

        public GalleryCustomSource()
        {
            Name = "";
            Url = "";
            Referer = "";
            Timeout = 25000;
        }

        public GalleryCustomSource Copy()
        {
            GalleryCustomSource copy = new GalleryCustomSource();
            copy.Name = Name;
            copy.Url = Url;
            copy.Referer = Referer;
            copy.Timeout = Timeout;
            return copy;
        }
    }

    public class GallerySourceDefinition
    {
        public string Name;
        public string Url;
        public string Referer;
        public int Timeout;
        public int Mode;
        public bool BuiltIn;
    }

    public static class GallerySourceCatalog
    {
        public const string DefaultName = "赫萝 · 横屏";
        public const int ModeDirect = 0;
        public const int ModePixivThumb = 2;

        private static readonly string[] BuiltInNames =
        {
            "赫萝 · 横屏",
            "P站速览 · 竖图"
        };

        private static readonly string[] BuiltInUrls =
        {
            "https://api.horosama.com/random.php?name=anime&type=pc&resolution=1080p",
            "https://pixiv.xiaoc.cn/v1/img/random?vertical=1"
        };

        private static readonly string[] BuiltInReferers =
        {
            "https://www.horosama.com/",
            "https://pixiv.xiaoc.cn/"
        };

        private static readonly int[] BuiltInTimeouts = { 25000, 20000 };

        public static List<GallerySourceDefinition> All(Config cfg)
        {
            List<GallerySourceDefinition> list = new List<GallerySourceDefinition>();
            for (int i = 0; i < BuiltInNames.Length; i++)
            {
                GallerySourceDefinition source = new GallerySourceDefinition();
                source.Name = BuiltInNames[i];
                source.Url = BuiltInUrls[i];
                source.Referer = BuiltInReferers[i];
                source.Timeout = BuiltInTimeouts[i];
                source.Mode = i == 1 ? ModePixivThumb : ModeDirect;
                source.BuiltIn = true;
                list.Add(source);
            }

            if (cfg == null || cfg.GalleryCustomSources == null) return list;
            foreach (GalleryCustomSource custom in cfg.GalleryCustomSources)
            {
                if (custom == null) continue;
                string name = (custom.Name ?? "").Trim();
                string url = (custom.Url ?? "").Trim();
                if (name.Length == 0 || url.Length == 0) continue;
                if (IsBuiltInName(name) || ContainsName(list, name)) continue;
                if (!IsHttpUrl(url)) continue;

                GallerySourceDefinition source = new GallerySourceDefinition();
                source.Name = name;
                source.Url = url;
                source.Referer = (custom.Referer ?? "").Trim();
                source.Timeout = custom.Timeout >= 5000 ? Math.Min(custom.Timeout, 90000) : 25000;
                source.Mode = ModeDirect;
                source.BuiltIn = false;
                list.Add(source);
            }
            return list;
        }

        public static string[] Names(Config cfg)
        {
            List<GallerySourceDefinition> sources = All(cfg);
            string[] names = new string[sources.Count];
            for (int i = 0; i < sources.Count; i++) names[i] = sources[i].Name;
            return names;
        }

        public static GallerySourceDefinition Find(Config cfg, string name)
        {
            List<GallerySourceDefinition> sources = All(cfg);
            if (sources.Count == 0) return null;
            foreach (GallerySourceDefinition source in sources)
            {
                if (source.Name == name) return source;
            }
            return sources[0];
        }

        public static bool NameExists(Config cfg, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (GallerySourceDefinition source in All(cfg))
            {
                if (source.Name == name) return true;
            }
            return false;
        }

        public static bool IsBuiltInName(string name)
        {
            foreach (string builtIn in BuiltInNames)
            {
                if (builtIn == name) return true;
            }
            return false;
        }

        public static bool IsHttpUrl(string url)
        {
            try
            {
                Uri uri = new Uri(url);
                return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
            }
            catch
            {
                return false;
            }
        }

        private static bool ContainsName(List<GallerySourceDefinition> sources, string name)
        {
            foreach (GallerySourceDefinition source in sources)
            {
                if (source.Name == name) return true;
            }
            return false;
        }
    }
}
