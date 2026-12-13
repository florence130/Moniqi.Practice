using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using Lumina;
using Lumina.Excel;
class ReadGameSheet {
 static void Main(string[] args){var data=new GameData(@"D:\ffxivsd\ff14_sd\game\sqpack",new LuminaOptions{PanicOnSheetChecksumMismatch=false});ExcelSheet<RawRow> sheet;try{sheet=data.Excel.GetSheet<RawRow>(Lumina.Data.Language.ChineseSimplified,args[0]);}catch{sheet=data.Excel.GetSheet<RawRow>(name:args[0]);}var rows=new List<object>();string search=args.Skip(1).FirstOrDefault(a=>a.StartsWith("find:"))?.Substring(5);IEnumerable<RawRow> selected=search!=null||args.Contains("--all")?sheet:args.Skip(1).Select(id=>sheet.GetRow(uint.Parse(id)));foreach(var row in selected){var values=new List<string>();for(int i=0;i<row.Columns.Count;i++)values.Add(row.ReadColumn(i)?.ToString());if(search==null||values.Any(v=>v!=null&&v.Contains(search,StringComparison.OrdinalIgnoreCase)))rows.Add(new{id=row.RowId,values});}Console.WriteLine(JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));}
}
