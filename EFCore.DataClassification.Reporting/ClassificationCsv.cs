using System.Text;
using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.Reporting {
    /// <summary>
    /// CSV as in RFC 4180, in UTF-8 with a byte order mark so that spreadsheets detect the encoding.
    /// </summary>
    internal static class ClassificationCsv {

        public static byte[] Write(IEnumerable<DatabaseColumnClassification> classifications) {
            var builder = new StringBuilder("Schema,Table,Column,Label,InformationType,Rank\r\n");

            foreach (var c in classifications) {
                builder.AppendJoin(',',
                        new[] { c.Schema, c.Table, c.Column, c.Label, c.InformationType, c.Rank }.Select(Field))
                    .Append("\r\n");
            }

            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            // GetBytes does not write the byte order mark.
            return [.. encoding.GetPreamble(), .. encoding.GetBytes(builder.ToString())];
        }

        private static string Field(string? value) {
            if (string.IsNullOrEmpty(value))
                return "";

            // Spreadsheets run a value that starts like this as a formula.
            if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
                value = "'" + value;

            return value.AsSpan().IndexOfAny(",\"\r\n") < 0
                ? value
                : $"\"{value.Replace("\"", "\"\"")}\"";
        }
    }
}
