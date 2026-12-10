using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace DbUpdater
{
    public class SqlBatch
    {
        public int Number { get; set; }
        public int StartLine { get; set; }
        public string Text { get; set; }
    }

    /// <summary>
    /// سكريبتات Visual Studio / DacFx مكتوبة بصيغة SQLCMD (:setvar و GO و $(DatabaseName)).
    /// الكلاس ده بيحوّلها لأجزاء (batches) ينفع تتنفذ مباشرة من غير sqlcmd.exe.
    /// </summary>
    public static class SqlCmdScriptParser
    {
        private static readonly Regex GoLine = new Regex(@"^\s*GO(\s+\d+)?\s*(--.*)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SetVarLine = new Regex(
            @"^\s*:setvar\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s+(?:""(?<quoted>(?:[^""]|"""")*)""|(?<plain>\S+))\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OnErrorLine = new Regex(@"^\s*:on\s+error\s+\w+\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex VariableRef = new Regex(@"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)",
            RegexOptions.CultureInvariant);

        /// <param name="forcedVariables">متغيرات ليها الأولوية على اللي مكتوب في السكريبت (زي اسم داتابيس العميل).</param>
        public static List<SqlBatch> Parse(string script, IDictionary<string, string> forcedVariables)
        {
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var forced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (forcedVariables != null)
            {
                foreach (KeyValuePair<string, string> kv in forcedVariables)
                {
                    vars[kv.Key] = kv.Value ?? "";
                    forced.Add(kv.Key);
                }
            }

            var batches = new List<SqlBatch>();
            var current = new StringBuilder();
            int startLine = 1;
            string[] lines = (script ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int lineNo = i + 1;

                Match setVar = SetVarLine.Match(line);
                if (setVar.Success)
                {
                    string name = setVar.Groups["name"].Value;
                    string value = setVar.Groups["quoted"].Success
                        ? setVar.Groups["quoted"].Value.Replace("\"\"", "\"")
                        : setVar.Groups["plain"].Value;
                    if (!forced.Contains(name)) vars[name] = value;
                    continue;
                }

                if (OnErrorLine.IsMatch(line)) continue;

                if (GoLine.IsMatch(line))
                {
                    AddBatch(batches, current, startLine);
                    startLine = lineNo + 1;
                    continue;
                }

                if (current.Length == 0) startLine = lineNo;
                current.Append(Substitute(line, vars)).Append("\r\n");
            }

            AddBatch(batches, current, startLine);
            return batches;
        }

        private static void AddBatch(List<SqlBatch> batches, StringBuilder current, int startLine)
        {
            string text = current.ToString();
            current.Length = 0;
            if (string.IsNullOrWhiteSpace(text)) return;
            batches.Add(new SqlBatch { Number = batches.Count + 1, StartLine = startLine, Text = text });
        }

        private static string Substitute(string line, Dictionary<string, string> vars)
        {
            if (line.IndexOf("$(", StringComparison.Ordinal) < 0) return line;
            return VariableRef.Replace(line, m =>
            {
                string value;
                return vars.TryGetValue(m.Groups["name"].Value, out value) ? value : m.Value;
            });
        }
    }

    public class ScriptExecutionException : Exception
    {
        public int BatchNumber { get; private set; }
        public int LineNumber { get; private set; }
        public string BatchText { get; private set; }

        public ScriptExecutionException(SqlBatch batch, Exception inner)
            : base("فشل تنفيذ الجزء رقم " + batch.Number + " من السكريبت: " + inner.Message, inner)
        {
            BatchNumber = batch.Number;
            LineNumber = batch.StartLine;
            BatchText = batch.Text;
        }
    }

    public static class SqlScriptRunner
    {
        /// <summary>ينفّذ الأجزاء بالترتيب على اتصال واحد، ويقف عند أول خطأ ويعمل rollback.</summary>
        public static void Execute(string connectionString, IList<SqlBatch> batches, Action<string> log,
            Action<int, int> progress)
        {
            var b = new SqlConnectionStringBuilder(connectionString);
            b.Pooling = false;
            bool transactedPartFailed = false;

            using (var conn = new SqlConnection(b.ConnectionString))
            {
                conn.InfoMessage += (s, e) =>
                {
                    if (e.Message.IndexOf("database update failed", StringComparison.OrdinalIgnoreCase) >= 0)
                        transactedPartFailed = true;
                    if (log != null) log(e.Message);
                };
                conn.Open();

                for (int i = 0; i < batches.Count; i++)
                {
                    SqlBatch batch = batches[i];
                    try
                    {
                        using (var cmd = new SqlCommand(batch.Text, conn))
                        {
                            cmd.CommandTimeout = 0; // التعديلات على الجداول الكبيرة ممكن تاخد وقت
                            cmd.ExecuteNonQuery();
                        }
                    }
                    catch (SqlException ex)
                    {
                        TryRollback(conn);
                        throw new ScriptExecutionException(batch, ex);
                    }

                    if (progress != null) progress(i + 1, batches.Count);
                }
            }

            if (transactedPartFailed)
                throw new InvalidOperationException(
                    "السكريبت بلّغ إن جزء الـ transaction فشل (The transacted portion of the database update failed). راجع السجل.");
        }

        private static void TryRollback(SqlConnection conn)
        {
            try
            {
                using (var cmd = new SqlCommand("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;", conn))
                    cmd.ExecuteNonQuery();
            }
            catch
            {
                // لو الاتصال اتقفل، SQL Server بيعمل rollback لوحده
            }
        }
    }
}
