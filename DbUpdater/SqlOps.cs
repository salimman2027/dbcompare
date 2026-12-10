using System;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;

namespace DbUpdater
{
    /// <summary>عمليات SQL Server المباشرة: اتصال، backup، مسارات الملفات.</summary>
    public static class SqlOps
    {
        public static object Scalar(string connectionString, string sql, params SqlParameter[] parameters)
        {
            using (var conn = new SqlConnection(connectionString))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.CommandTimeout = 120;
                if (parameters != null)
                    foreach (SqlParameter p in parameters) cmd.Parameters.Add(p);
                conn.Open();
                object value = cmd.ExecuteScalar();
                return value == DBNull.Value ? null : value;
            }
        }

        public static void Execute(string connectionString, string sql, params SqlParameter[] parameters)
        {
            using (var conn = new SqlConnection(connectionString))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.CommandTimeout = 120;
                if (parameters != null)
                    foreach (SqlParameter p in parameters) cmd.Parameters.Add(p);
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }

        public static SqlParameter P(string name, object value)
        {
            return new SqlParameter(name, value ?? DBNull.Value);
        }

        public static void TestConnection(string connectionString)
        {
            Scalar(connectionString, "SELECT DB_NAME()");
        }

        public static string QuoteName(string name)
        {
            return "[" + name.Replace("]", "]]") + "]";
        }

        /// <summary>
        /// متغيرات السكريبت (SQLCMD) زي ما Visual Studio بيحطها:
        /// اسم الداتابيس ومسارات ملفات الداتا واللوج عند العميل.
        /// </summary>
        public static Dictionary<string, string> GetSqlCmdVariables(string connectionString, string databaseName)
        {
            string dataFile = Scalar(connectionString,
                "SELECT TOP 1 physical_name FROM sys.database_files WHERE type = 0 ORDER BY file_id") as string;
            string logFile = Scalar(connectionString,
                "SELECT TOP 1 physical_name FROM sys.database_files WHERE type = 1 ORDER BY file_id") as string;

            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            vars["DatabaseName"] = databaseName;
            vars["DefaultFilePrefix"] = databaseName;
            vars["DefaultDataPath"] = FolderOf(dataFile);
            vars["DefaultLogPath"] = FolderOf(logFile ?? dataFile);
            return vars;
        }

        private static string FolderOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            int i = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            return i >= 0 ? path.Substring(0, i + 1) : "";
        }

        /// <summary>
        /// Backup كامل (COPY_ONLY علشان ما يبوظش خطة الـ backup بتاعة العميل).
        /// الملف بيتحفظ على السيرفر نفسه في فولدر الـ backup الافتراضي.
        /// بيرجّع مسار الملف.
        /// </summary>
        public static string Backup(string connectionString, string databaseName, Action<string> log)
        {
            string dir = GetBackupDirectory(connectionString);
            string file = AppPaths.SafeFileName(databaseName) + "_BeforeUpdate_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak";
            string target = string.IsNullOrWhiteSpace(dir) ? file : JoinServerPath(dir, file);

            string sql = "BACKUP DATABASE " + QuoteName(databaseName) + " TO DISK = N'" + target.Replace("'", "''") +
                         "' WITH COPY_ONLY, INIT, STATS = 10";
            try
            {
                RunWithMessages(connectionString, sql + ", COMPRESSION", log);
            }
            catch (SqlException ex)
            {
                // Express والإصدارات القديمة مش بتدعم الضغط
                if (ex.Message.IndexOf("COMPRESSION", StringComparison.OrdinalIgnoreCase) < 0) throw;
                log("السيرفر ده مش بيدعم ضغط الـ backup، هياخده من غير ضغط...");
                RunWithMessages(connectionString, sql, log);
            }

            string actual = null;
            try
            {
                actual = Scalar(connectionString,
                    @"SELECT TOP 1 mf.physical_device_name
                      FROM msdb.dbo.backupset bs
                      JOIN msdb.dbo.backupmediafamily mf ON bs.media_set_id = mf.media_set_id
                      WHERE bs.database_name = @db
                      ORDER BY bs.backup_finish_date DESC",
                    P("@db", databaseName)) as string;
            }
            catch
            {
                // مش مهم، هنرجّع المسار اللي احنا كتبناه
            }
            return string.IsNullOrWhiteSpace(actual) ? target : actual;
        }

        private static string GetBackupDirectory(string connectionString)
        {
            try
            {
                // SQL Server 2019 وأحدث
                string v = Scalar(connectionString,
                    "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(4000))") as string;
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            catch { }

            try
            {
                // الإصدارات الأقدم: من الـ registry بتاع SQL Server
                string v = Scalar(connectionString,
                    @"DECLARE @dir NVARCHAR(4000);
                      EXEC master.dbo.xp_instance_regread N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'BackupDirectory', @dir OUTPUT;
                      SELECT @dir;") as string;
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            catch { }

            // لو معرفناش، اسم الملف لوحده بيخلي SQL Server يحطه في الفولدر الافتراضي
            return null;
        }

        private static string JoinServerPath(string dir, string file)
        {
            bool unix = dir.Contains("/") && !dir.Contains("\\");
            char sep = unix ? '/' : '\\';
            return dir.TrimEnd('\\', '/') + sep + file;
        }

        private static void RunWithMessages(string connectionString, string sql, Action<string> log)
        {
            using (var conn = new SqlConnection(connectionString))
            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.CommandTimeout = 0;
                if (log != null) conn.InfoMessage += (s, e) => log(e.Message);
                conn.Open();
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// جدول رقم الإصدار. لازم يكون موجود في الداتابيس الأصلية كمان،
    /// علشان المقارنة ما تشوفوش "زيادة" عند العميل وتحاول تمسحه.
    /// </summary>
    public static class VersionTable
    {
        public const string TableName = "[dbo].[DbSchemaVersion]";

        public const string CreateSql = @"IF OBJECT_ID(N'[dbo].[DbSchemaVersion]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DbSchemaVersion] (
        [Id]              INT            IDENTITY (1, 1) NOT NULL,
        [Version]         NVARCHAR (50)  NOT NULL,
        [PreviousVersion] NVARCHAR (50)  NULL,
        [AppliedAt]       DATETIME       CONSTRAINT [DF_DbSchemaVersion_AppliedAt] DEFAULT (GETDATE()) NOT NULL,
        [AppliedBy]       NVARCHAR (128) NULL,
        [Notes]           NVARCHAR (400) NULL,
        CONSTRAINT [PK_DbSchemaVersion] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
END";

        public static bool Exists(string connectionString)
        {
            object v = SqlOps.Scalar(connectionString,
                "SELECT CASE WHEN OBJECT_ID(N'[dbo].[DbSchemaVersion]', N'U') IS NULL THEN 0 ELSE 1 END");
            return Convert.ToInt32(v) == 1;
        }

        /// <summary>آخر إصدار متسجّل، أو null لو الجدول مش موجود أو فاضي.</summary>
        public static string ReadCurrentVersion(string connectionString)
        {
            if (!Exists(connectionString)) return null;
            string v = SqlOps.Scalar(connectionString,
                "SELECT TOP 1 [Version] FROM [dbo].[DbSchemaVersion] ORDER BY [Id] DESC") as string;
            return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        }

        public static void EnsureExists(string connectionString)
        {
            SqlOps.Execute(connectionString, CreateSql);
        }

        public static void Record(string connectionString, string version, string previousVersion, string notes)
        {
            EnsureExists(connectionString);
            SqlOps.Execute(connectionString,
                @"INSERT INTO [dbo].[DbSchemaVersion] ([Version], [PreviousVersion], [AppliedAt], [AppliedBy], [Notes])
                  VALUES (@v, @p, GETDATE(), @by, @notes)",
                SqlOps.P("@v", version),
                SqlOps.P("@p", previousVersion),
                SqlOps.P("@by", Environment.MachineName + "\\" + Environment.UserName),
                SqlOps.P("@notes", notes));
        }
    }
}
