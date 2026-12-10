using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace DbUpdater
{
    public class ReleaseInfo
    {
        public string Version { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Notes { get; set; }
        public string FileName { get; set; }
        public string SourceServer { get; set; }
        public string SourceDatabase { get; set; }
    }

    [XmlRoot("Releases")]
    public class ReleaseIndex
    {
        [XmlElement("Release")]
        public List<ReleaseInfo> Items { get; set; }

        public ReleaseIndex()
        {
            Items = new List<ReleaseInfo>();
        }
    }

    /// <summary>
    /// فولدر الإصدارات: فيه ملف dacpac لكل إصدار + ملف releases.xml بالترتيب.
    /// آخر إصدار = آخر واحد اتعمل.
    /// </summary>
    public class ReleaseStore
    {
        public const string IndexFileName = "releases.xml";
        private static readonly Regex ValidName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,49}$", RegexOptions.CultureInvariant);

        private List<ReleaseInfo> items = new List<ReleaseInfo>();

        public string Folder { get; private set; }
        public string LoadError { get; private set; }

        public ReleaseStore(string folder)
        {
            Folder = folder;
            Load();
        }

        public IList<ReleaseInfo> Releases
        {
            get { return items.AsReadOnly(); }
        }

        public ReleaseInfo Latest
        {
            get { return items.Count == 0 ? null : items[items.Count - 1]; }
        }

        private string IndexPath
        {
            get { return Path.Combine(Folder, IndexFileName); }
        }

        private void Load()
        {
            items = new List<ReleaseInfo>();
            LoadError = null;
            if (!File.Exists(IndexPath)) return;
            try
            {
                using (var fs = File.OpenRead(IndexPath))
                {
                    var index = (ReleaseIndex)new XmlSerializer(typeof(ReleaseIndex)).Deserialize(fs);
                    items = (index.Items ?? new List<ReleaseInfo>())
                        .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Version) && !string.IsNullOrWhiteSpace(r.FileName))
                        .OrderBy(r => r.CreatedAt)
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                LoadError = "ملف " + IndexFileName + " في فولدر الإصدارات مش مقروء: " + ex.Message;
            }
        }

        public void Save()
        {
            if (LoadError != null)
                throw new UserMessageException(LoadError + "\nصلّح الملف أو امسحه الأول، علشان ما نكتبش فوقه.");
            Directory.CreateDirectory(Folder);
            XmlFile.SafeWrite(IndexPath, typeof(ReleaseIndex), new ReleaseIndex { Items = items });
        }

        public ReleaseInfo Find(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return null;
            return items.FirstOrDefault(r => string.Equals(r.Version, version.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public string PathOf(ReleaseInfo release)
        {
            return Path.Combine(Folder, release.FileName);
        }

        public bool FileExists(ReleaseInfo release)
        {
            return release != null && File.Exists(PathOf(release));
        }

        public void Add(ReleaseInfo release)
        {
            items.Add(release);
            items = items.OrderBy(r => r.CreatedAt).ToList();
            Save();
        }

        /// <summary>اسم مقترح للإصدار الجديد: تاريخ النهارده، ولو موجود نزود -2، -3 ...</summary>
        public string SuggestVersion()
        {
            string baseName = DateTime.Now.ToString("yyyy.MM.dd");
            if (IsFree(baseName)) return baseName;
            for (int i = 2; ; i++)
            {
                string candidate = baseName + "-" + i;
                if (IsFree(candidate)) return candidate;
            }
        }

        public bool IsFree(string version)
        {
            return Find(version) == null && !File.Exists(Path.Combine(Folder, version + ".dacpac"));
        }

        public static bool IsValidVersionName(string version)
        {
            return !string.IsNullOrWhiteSpace(version) && ValidName.IsMatch(version.Trim());
        }
    }
}
