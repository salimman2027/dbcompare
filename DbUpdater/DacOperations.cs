using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.SqlServer.Dac;

namespace DbUpdater
{
    /// <summary>
    /// كل الشغل مع DacFx (نفس المكتبة اللي Schema Compare في Visual Studio شغال بيها).
    /// </summary>
    public static class DacOperations
    {
        // حاجات الأمان (يوزرات، لوجنز، صلاحيات) بتختلف من عميل للتاني، فمش بنلمسها خالص
        private static readonly ObjectType[] SecurityObjectTypes =
        {
            ObjectType.Users,
            ObjectType.Logins,
            ObjectType.RoleMembership,
            ObjectType.Permissions,
            ObjectType.ServerRoleMembership,
            ObjectType.ServerRoles,
            ObjectType.DatabaseRoles
        };

        public static DacDeployOptions CreateDeployOptions(bool dropObjectsNotInSource)
        {
            var o = new DacDeployOptions();

            // أمان الداتا: لو فيه عمود أو جدول فيه داتا هيتمسح، السكريبت يوقف
            o.BlockOnPossibleDataLoss = true;

            // أهم option للسرعة: ما يعيدش بناء الجدول كله لو ترتيب الأعمدة مختلف
            o.IgnoreColumnOrder = true;

            // لو اتضاف عمود NOT NULL من غير default، يحط قيمة افتراضية بدل ما يفشل
            o.GenerateSmartDefaults = true;

            // نحذف الحاجات اللي اتشالت من الأصلية؟ (اختيار من الشاشة)
            o.DropObjectsNotInSource = dropObjectsNotInSource;

            // السكريبت كله جوه transaction على قد ما ينفع
            o.IncludeTransactionalScripts = true;

            // ما نغيرش إعدادات الداتابيس نفسها عند العميل (recovery model وغيره)
            o.ScriptDatabaseOptions = false;

            // الأصلية ممكن تكون على SQL Server أحدث من العميل
            o.AllowIncompatiblePlatform = true;

            o.IgnorePermissions = true;
            o.IgnoreRoleMembership = true;
            o.IgnoreLoginSids = true;
            o.IgnoreUserSettingsObjects = true;
            o.IgnoreFileAndLogFilePath = true;
            o.IgnoreFilegroupPlacement = true;

            o.ExcludeObjectTypes = SecurityObjectTypes;
            o.DoNotDropObjectTypes = SecurityObjectTypes;

            o.CommandTimeout = 1200;
            return o;
        }

        private static DacExtractOptions CreateExtractOptions()
        {
            var o = new DacExtractOptions();
            o.ExtractAllTableData = false;               // schema بس، من غير داتا
            o.ExtractApplicationScopedObjectsOnly = true;
            o.ExtractReferencedServerScopedElements = false;
            o.IgnorePermissions = true;
            o.VerifyExtraction = false;
            return o;
        }

        /// <summary>يطلّع dacpac (schema بس) من الداتابيس الأصلية.</summary>
        public static void ExtractRelease(string connectionString, string databaseName, string targetPath,
            string version, string description, Action<string> log)
        {
            var services = new DacServices(connectionString);
            Hook(services, log);
            services.Extract(targetPath, databaseName, databaseName, ToAppVersion(version),
                description ?? "", null, CreateExtractOptions());
        }

        /// <summary>
        /// السريع: يقارن ملف dacpac بملف dacpac (إصدار العميل ← آخر إصدار) من غير ما يلمس داتابيس العميل.
        /// </summary>
        public static string ScriptFromPackages(string newPackagePath, string clientPackagePath,
            string targetDatabaseName, bool dropObjectsNotInSource)
        {
            using (DacPackage source = DacPackage.Load(newPackagePath))
            using (DacPackage target = DacPackage.Load(clientPackagePath))
            {
                return DacServices.GenerateDeployScript(source, target, targetDatabaseName,
                    CreateDeployOptions(dropObjectsNotInSource));
            }
        }

        /// <summary>
        /// البطيء: يقارن آخر إصدار بداتابيس العميل نفسها (أول مرة، أو لو حد عدّل فيها بإيده).
        /// </summary>
        public static string ScriptAgainstDatabase(string newPackagePath, string connectionString,
            string targetDatabaseName, bool dropObjectsNotInSource, Action<string> log)
        {
            var services = new DacServices(connectionString);
            Hook(services, log);
            using (DacPackage source = DacPackage.Load(newPackagePath))
            {
                return services.GenerateDeployScript(source, targetDatabaseName,
                    CreateDeployOptions(dropObjectsNotInSource));
            }
        }

        /// <summary>عدد التغييرات بين إصدارين (علشان نعرف لو الإصدار الجديد ما فيهوش جديد).</summary>
        public static int CountChanges(string olderPackagePath, string newerPackagePath)
        {
            using (DacPackage source = DacPackage.Load(newerPackagePath))
            using (DacPackage target = DacPackage.Load(olderPackagePath))
            {
                string xml = DacServices.GenerateDeployReport(source, target, "CompareDb", CreateDeployOptions(true));
                XDocument doc = XDocument.Parse(xml);
                return doc.Descendants().Count(e =>
                    e.Name.LocalName == "Item" && e.Parent != null && e.Parent.Name.LocalName == "Operation");
            }
        }

        /// <summary>التحذيرات اللي DacFx بيكتبها في أول السكريبت لو فيه احتمال داتا تضيع.</summary>
        public static List<string> FindDataLossWarnings(string script)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(script)) return result;
            foreach (string raw in script.Split('\n'))
            {
                string line = raw.Trim().TrimStart('/', '*').TrimEnd('/', '*').Trim();
                if (line.IndexOf("data loss could occur", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (line.IndexOf("RAISERROR", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (line.IndexOf("PRINT", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!result.Contains(line)) result.Add(line);
            }
            return result;
        }

        private static void Hook(DacServices services, Action<string> log)
        {
            if (log == null) return;
            services.Message += (s, e) => log(e.Message.ToString());
            services.ProgressChanged += (s, e) =>
            {
                if (e.Status == DacOperationStatus.Running) log(e.Message);
            };
        }

        /// <summary>"2026.12.10-2" → Version(2026, 12, 10, 2)</summary>
        private static Version ToAppVersion(string label)
        {
            var numbers = new List<int>();
            foreach (Match m in Regex.Matches(label ?? "", @"\d+"))
            {
                int n;
                if (numbers.Count == 4 || !int.TryParse(m.Value, out n)) break;
                numbers.Add(n);
            }
            while (numbers.Count < 2) numbers.Add(0);
            switch (numbers.Count)
            {
                case 2: return new Version(numbers[0], numbers[1]);
                case 3: return new Version(numbers[0], numbers[1], numbers[2]);
                default: return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
            }
        }
    }
}
