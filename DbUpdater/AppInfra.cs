using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;
using Microsoft.Data.SqlClient;

namespace DbUpdater
{
    /// <summary>رسالة للمستخدم من غير تفاصيل تقنية.</summary>
    public class UserMessageException : Exception
    {
        public UserMessageException(string message) : base(message) { }
    }

    /// <summary>أماكن ملفات البرنامج. البرنامج "portable": كل حاجة جنب الـ exe لو ينفع نكتب هناك.</summary>
    public static class AppPaths
    {
        public static readonly string BaseDir = ResolveBaseDir();

        private static string ResolveBaseDir()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            if (CanWrite(exeDir)) return exeDir;

            string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DbUpdater");
            Directory.CreateDirectory(docs);
            return docs;
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string SettingsFile { get { return Path.Combine(BaseDir, "settings.xml"); } }
        public static string ScriptsDir { get { return Path.Combine(BaseDir, "Scripts"); } }
        public static string LogsDir { get { return Path.Combine(BaseDir, "Logs"); } }
        public static string HistoryFile { get { return Path.Combine(BaseDir, "history.csv"); } }
        public static string DefaultReleasesDir { get { return Path.Combine(BaseDir, "Releases"); } }

        public static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "unnamed";
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char ch in name.Trim())
                sb.Append(invalid.Contains(ch) ? '_' : ch);
            return sb.ToString();
        }
    }

    /// <summary>تشفير الباسوردات بحساب الويندوز الحالي (DPAPI).</summary>
    public static class Secret
    {
        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return null;
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        public static string Unprotect(string protectedText)
        {
            if (string.IsNullOrEmpty(protectedText)) return "";
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(protectedText), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                // الملف اتنقل لجهاز أو يوزر تاني: الباسورد لازم يتكتب تاني
                return "";
            }
        }
    }

    /// <summary>بيانات الاتصال بداتابيس (الأصلية أو عميل).</summary>
    public class DbConnectionInfo
    {
        public string Name { get; set; }
        public string Server { get; set; }
        public string Database { get; set; }
        public bool IntegratedSecurity { get; set; }
        public string UserName { get; set; }
        public string ProtectedPassword { get; set; }

        public DbConnectionInfo()
        {
            IntegratedSecurity = true;
        }

        [XmlIgnore]
        public string Password
        {
            get { return Secret.Unprotect(ProtectedPassword); }
            set { ProtectedPassword = Secret.Protect(value); }
        }

        [XmlIgnore]
        public string Key
        {
            get { return ((Server ?? "").Trim() + "|" + (Database ?? "").Trim()).ToLowerInvariant(); }
        }

        [XmlIgnore]
        public string DisplayName
        {
            get { return string.IsNullOrWhiteSpace(Name) ? (Database ?? "").Trim() : Name.Trim(); }
        }

        public void Validate(string what)
        {
            if (string.IsNullOrWhiteSpace(Server))
                throw new UserMessageException("اكتب اسم السيرفر بتاع " + what + ".");
            if (string.IsNullOrWhiteSpace(Database))
                throw new UserMessageException("اكتب اسم الداتابيس بتاعة " + what + ".");
            if (!IntegratedSecurity && string.IsNullOrWhiteSpace(UserName))
                throw new UserMessageException("اكتب اليوزر بتاع " + what + "، أو اختار Windows Authentication.");
        }

        public string BuildConnectionString()
        {
            var b = new SqlConnectionStringBuilder("Encrypt=False;TrustServerCertificate=True");
            b.DataSource = (Server ?? "").Trim();
            b.InitialCatalog = (Database ?? "").Trim();
            if (IntegratedSecurity)
            {
                b.IntegratedSecurity = true;
            }
            else
            {
                b.IntegratedSecurity = false;
                b.UserID = UserName ?? "";
                b.Password = Password ?? "";
            }
            b.ApplicationName = "DbUpdater";
            b.ConnectTimeout = 15;
            return b.ConnectionString;
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    [XmlRoot("Settings")]
    public class AppSettings
    {
        public DbConnectionInfo Master { get; set; }
        public string ReleasesFolder { get; set; }
        public string LastClient { get; set; }

        [XmlArray("Clients"), XmlArrayItem("Client")]
        public List<DbConnectionInfo> Clients { get; set; }

        public AppSettings()
        {
            Master = new DbConnectionInfo();
            Clients = new List<DbConnectionInfo>();
        }

        public static AppSettings Load()
        {
            string path = AppPaths.SettingsFile;
            if (!File.Exists(path)) return new AppSettings();
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var s = (AppSettings)new XmlSerializer(typeof(AppSettings)).Deserialize(fs);
                    if (s.Master == null) s.Master = new DbConnectionInfo();
                    if (s.Clients == null) s.Clients = new List<DbConnectionInfo>();
                    return s;
                }
            }
            catch (Exception ex)
            {
                // ملف إعدادات بايظ: نحتفظ بنسخة منه ونبدأ من جديد
                try { File.Copy(path, path + ".broken_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), true); } catch { }
                FileLog.Write("settings.xml could not be read: " + ex.Message);
                return new AppSettings();
            }
        }

        public void Save()
        {
            string path = AppPaths.SettingsFile;
            XmlFile.SafeWrite(path, typeof(AppSettings), this);
        }
    }

    internal static class XmlFile
    {
        /// <summary>يكتب في ملف مؤقت الأول وبعدين يبدّل، علشان الملف ما يبوظش لو حصل حاجة في النص.</summary>
        public static void SafeWrite(string path, Type type, object value)
        {
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
                new XmlSerializer(type).Serialize(fs, value);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
    }

    /// <summary>سجل التحديثات في ملف CSV يتفتح بـ Excel.</summary>
    public static class History
    {
        private static readonly object Sync = new object();

        public static void Append(string client, string server, string database, string fromVersion, string toVersion,
            string result, TimeSpan duration, string scriptPath, string backupPath, string error)
        {
            try
            {
                lock (Sync)
                {
                    bool isNew = !File.Exists(AppPaths.HistoryFile);
                    var sb = new StringBuilder();
                    if (isNew)
                        sb.AppendLine("Date,Client,Server,Database,From,To,Result,Duration,Script,Backup,Error");
                    string[] fields =
                    {
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), client, server, database, fromVersion, toVersion,
                        result, duration.ToString(@"hh\:mm\:ss"), scriptPath, backupPath, error
                    };
                    sb.AppendLine(string.Join(",", fields.Select(Csv)));
                    File.AppendAllText(AppPaths.HistoryFile, sb.ToString(), new UTF8Encoding(true));
                }
            }
            catch (Exception ex)
            {
                FileLog.Write("history.csv write failed: " + ex.Message);
            }
        }

        private static string Csv(string value)
        {
            string v = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }
    }

    /// <summary>نسخة من السجل في ملف لكل يوم (Logs\yyyy-MM-dd.log).</summary>
    public static class FileLog
    {
        private static readonly object Sync = new object();

        public static void Write(string line)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(AppPaths.LogsDir);
                    string file = Path.Combine(AppPaths.LogsDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                    File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss") + "  " + line + Environment.NewLine, new UTF8Encoding(true));
                }
            }
            catch
            {
                // السجل مش أهم من الشغل نفسه
            }
        }
    }
}
