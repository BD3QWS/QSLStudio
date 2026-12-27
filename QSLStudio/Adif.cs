using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace QslStudio
{
    internal sealed class Qso
    {
        internal string Station, Other, Date, Utc, Frequency, Band, Mode, Rst, Downlink, Satellite, OtherGrid, Via, Note, Sent, Received, QslSent, QslReceived;
        internal bool Swl;

        internal void CheckStation(string own)
        {
            if (Station.Length > 0 && own.Length > 0 && !Station.Equals(own, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("日志中的本台呼号为 " + Station + "，当前卡片为 " + own + "。请先切换台站资料，或只勾选「" + own + "」的记录。");
        }
        internal static void CheckBatch(Project project, IList<Qso> records)
        {
            if (records.Count == 0) throw new InvalidDataException("请勾选要导出的记录。");
            string current = project.StationCall;
            string own = current.Length == 0 ? records[0].Station : current;
            if (own.Length == 0)
                throw new InvalidDataException("请先在「本台」填写实际呼号，再批量导出。");
            foreach (var record in records)
            {
                record.CheckStation(own);
                if (current.Length == 0 && record.Station.Length == 0)
                    throw new InvalidDataException("有勾选的记录未注明本台呼号。请先在「本台」填好呼号再导出。");
            }
        }
        internal void Apply(Project project)
        {
            string own = project.StationCall;
            CheckStation(own);
            project.ClearDemoFields();
            if (own.Length == 0 && Station.Length > 0) project.Values["own"] = Station;
            foreach (var field in Field.All) if (!field.Station) project.Values[field.Key] = "";
            string back = project.TemplateOn(1);
            project.Values["other"] = Other;
            project.Values["date"] = Date;
            project.Values["utc"] = Utc;
            project.Values["mhz"] = Templates.FrequencyFor(back, Frequency, Band);
            project.Values["mode"] = Mode;
            project.Values["rst"] = Rst;
            project.Values["confirm"] = Swl ? "SWL" : "QSO";
            project.Values["sat"] = Satellite;
            project.Values["mhzRx"] = Downlink;
            project.Values["otherGrid"] = OtherGrid;
            project.Values["via"] = Via;
            project.Values["note"] = Note;
            project.Values["stx"] = Sent;
            project.Values["srx"] = Received;
        }
    }

    internal sealed class AdifLog
    {
        internal readonly List<Qso> Records = new List<Qso>();
        internal int Skipped;

        private static readonly HashSet<string> Columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "STATION_CALLSIGN", "CALL", "QSO_DATE", "TIME_ON", "FREQ", "BAND", "FREQ_RX", "MODE", "SUBMODE", "RST_SENT",
            "SAT_NAME", "GRIDSQUARE", "QSL_VIA", "QSLMSG", "QSLMSG_INTL", "STX_STRING", "STX", "SRX_STRING", "SRX", "SWL", "QSL_SENT", "QSL_RCVD"
        };

        internal static AdifLog Read(string path)
        {
            if (new FileInfo(path).Length > 32L * 1024 * 1024)
                throw new InvalidDataException("此日志超过 32 MB。请在日志软件里按日期分段导出 ADIF 文件。");
            var log = new AdifLog();
            byte[] bytes = File.ReadAllBytes(path);
            Encoding enc = new UTF8Encoding(false, true);
            string text;
            try { text = enc.GetString(bytes); }
            catch (DecoderFallbackException)
            {
                try
                {
                    enc = Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                    text = enc.GetString(bytes);
                }
                catch (DecoderFallbackException) { enc = Encoding.GetEncoding(1252); text = enc.GetString(bytes); }
                catch (ArgumentException) { enc = Encoding.Default; text = enc.GetString(bytes); }
            }
            int start = text.IndexOf("<EOH>", StringComparison.OrdinalIgnoreCase);
            start = start < 0 ? 0 : start + 5;
            while (start < text.Length)
            {
                int end = text.IndexOf("<EOR>", start, StringComparison.OrdinalIgnoreCase);
                if (end < 0) { if (text.IndexOf('<', start) >= 0) log.Skipped++; break; }
                if (!log.Record(text.Substring(start, end - start), enc)) log.Skipped++;
                start = end + 5;
            }
            if (log.Records.Count == 0) throw new InvalidDataException("日志中没有找到包含对方呼号的 ADIF 记录。");
            return log;
        }

        private bool Record(string line, Encoding encoding)
        {
            var columns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int pos = 0;
            while ((pos = line.IndexOf('<', pos)) >= 0)
            {
                int close = line.IndexOf('>', pos);
                if (close < 0 || close - pos > 256) return false;
                string[] tag = line.Substring(pos + 1, close - pos - 1).Split(':');
                pos = close + 1;
                int length;
                if (tag.Length < 2 || !int.TryParse(tag[1].Trim(), NumberStyles.None, Files.Inv, out length)) return false;
                int next = line.IndexOf('<', pos);
                if (next < 0) next = line.Length;
                int count = next - pos;
                if (length > count)
                {
                    int last = next;
                    while (last > pos && char.IsWhiteSpace(line[last - 1])) last--;
                    int bytes = encoding.GetByteCount(line.Substring(pos, last - pos));
                    if (length < bytes || length - bytes > next - last) return false;
                    length = last - pos;
                }
                string key = tag[0].Trim();
                if (Columns.Contains(key)) columns[key] = line.Substring(pos, Math.Min(length, 4096)).Trim();
                pos += length;
            }
            AddRecord(columns);
            return true;
        }

        private static string Value(Dictionary<string, string> fields, string key, int max = 120)
        {
            string value;
            return fields.TryGetValue(key, out value) ? Files.Cut(value, max) : "";
        }
        private static string First(Dictionary<string, string> fields, string primary, string fallback, int max = 120)
        {
            string value = Value(fields, primary, max);
            return value.Length > 0 ? value : Value(fields, fallback, max);
        }
        private static string Format(string input, string[] formats, string output)
        {
            DateTime result;
            return DateTime.TryParseExact(input, formats, Files.Inv, DateTimeStyles.None, out result) ? result.ToString(output, Files.Inv) : "";
        }
        private static readonly string[] DateFormats = { "yyyyMMdd" }, TimeFormats = { "HHmm", "HHmmss" };

        private void AddRecord(Dictionary<string, string> data)
        {
            string other = Value(data, "CALL", 48).ToUpperInvariant();
            if (other.Length == 0) { Skipped++; return; }
            Records.Add(new Qso {
                Station = Value(data, "STATION_CALLSIGN", 48).ToUpperInvariant(), Other = other,
                Date = Format(Value(data, "QSO_DATE"), DateFormats, "yyyy-MM-dd"),
                Utc = Format(Value(data, "TIME_ON"), TimeFormats, "HH:mm"),
                Frequency = Value(data, "FREQ", 32), Band = Value(data, "BAND", 24),
                Mode = First(data, "SUBMODE", "MODE", 32).ToUpperInvariant(), Rst = Value(data, "RST_SENT", 24),
                Downlink = Value(data, "FREQ_RX", 32), Satellite = Value(data, "SAT_NAME", 64),
                OtherGrid = Value(data, "GRIDSQUARE", 16), Via = Value(data, "QSL_VIA"),
                Note = First(data, "QSLMSG_INTL", "QSLMSG", 420), Sent = First(data, "STX_STRING", "STX"),
                QslSent = Value(data, "QSL_SENT").ToUpperInvariant(), QslReceived = Value(data, "QSL_RCVD").ToUpperInvariant(),
                Received = First(data, "SRX_STRING", "SRX"), Swl = Value(data, "SWL").Equals("Y", StringComparison.OrdinalIgnoreCase)
            });
        }
    }
}
