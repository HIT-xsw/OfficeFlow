using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OfficeFlow;

public static partial class Batches
{
    // Generic merge is lossless text, including source formulas. Monthly is the typed finance export.
    private static string Merge(Sheet[] sheets, JsonElement options, string stage, List<object> items)
    {
        var names = sheets.SelectMany(s => s.Columns).Distinct(Names).ToArray();
        var allColumns = new HashSet<string>(names, Names);
        string Extra(string name)
        {
            while (!allColumns.Add(name)) name = "_" + name;
            return name;
        }
        string[] headers = [.. names, Extra("来源文件"), Extra("来源行")];
        int count = 0;
        foreach (var sheet in sheets)
        {
            if (!new HashSet<string>(sheet.Columns, Names).SetEquals(sheets[0].Columns))
                Review(items, "schema:" + sheet.Source, sheet.Source, "列名与首表不同，已按列名并集对齐，缺列留空");
            if (sheet.Data.Any(row => row.Any(Formula)))
                Review(items, "formula:" + sheet.Source, sheet.Source, "含公式，合并副本仅保留公式原文，未执行或重算");
        }
        IEnumerable<object?[]> Rows()
        {
            foreach (var sheet in sheets)
            {
                var map = names.Select(sheet.Find).ToArray();
                foreach (var (row, line) in Selected(sheet, options, items))
                {
                    var result = new object?[headers.Length];
                    for (var i = 0; i < map.Length; i++) result[i] = map[i] >= 0 ? At(row, map[i]) : null;
                    result[^2] = sheet.Source;
                    result[^1] = line;
                    count++;
                    yield return result;
                }
            }
        }
        const string file = "表格合并.xlsx";
        BatchWorkbook.Write(stage, file, headers, Rows());
        Report(items, file);
        return $"已按列名合并 {sheets.Length} 份表格，共 {count} 行。原始值及公式以文本保留。";
    }

    private static string Compare(Sheet[] sheets, JsonElement options, string stage, List<object> items)
    {
        var oldSheet = sheets[0];
        var newSheet = sheets[1];
        var id1 = oldSheet.Column(options, "idColumn", IdNames);
        var id2 = newSheet.Column(options, "idColumn", IdNames);
        var left = Selected(oldSheet, options, items).ToLookup(v => Value(v.Row, id1), Names);
        var right = Selected(newSheet, options, items).ToLookup(v => Value(v.Row, id2), Names);
        var fields = oldSheet.Columns.Where((_, i) => i != id1)
            .Concat(newSheet.Columns.Where((_, i) => i != id2))
            .Distinct(Names).Select(h => (name: h, a: oldSheet.Find(h), b: newSheet.Find(h))).ToList();
        var changes = new List<object?[]>();
        int adds = 0, removals = 0, edits = 0, pending = 0, same = 0;
        if (!new HashSet<string>(oldSheet.Columns, Names).SetEquals(newSheet.Columns))
            Review(items, $"diff:{pending++}", "列名变化", "原表与新表列名不同，请核对新增和移除的列");
        foreach (var key in left.Select(g => g.Key).Union(right.Select(g => g.Key), Names))
        {
            var a = left[key].ToList();
            var b = right[key].ToList();
            if (key.Length == 0 || Formula(key) || a.Count > 1 || b.Count > 1)
            {
                var reason = key.Length == 0 ? "空主键" : Formula(key) ? "主键是公式" : "重复主键";
                foreach (var row in a) changes.Add([key, reason, "", "", "", oldSheet.Source, row.Line, "", null]);
                foreach (var row in b) changes.Add([key, reason, "", "", "", "", null, newSheet.Source, row.Line]);
                Review(items, $"diff:{pending++}", key.Length == 0 ? "缺少编号" : key, $"{reason}，原表 {a.Count} 行，新表 {b.Count} 行");
                continue;
            }
            if (a.Count == 0)
            {
                adds++;
                changes.Add([key, "新增", "", "", "", "", null, newSheet.Source, b[0].Line]);
                continue;
            }
            if (b.Count == 0)
            {
                removals++;
                changes.Add([key, "移除", "", "", "", oldSheet.Source, a[0].Line, "", null]);
                continue;
            }
            var changed = false;
            foreach (var f in fields)
            {
                var v1 = At(a[0].Row, f.a);
                var v2 = At(b[0].Row, f.b);
                if (f.a >= 0 && f.b >= 0 && v1 == v2) continue;
                changed = true;
                var kind = f.a < 0 ? "新增列" : f.b < 0 ? "移除列" : "修改";
                if (Formula(v1) || Formula(v2))
                {
                    kind = Formula(v1) && !Formula(v2) ? "公式被替换" : "公式变化";
                    Review(items, $"diff:{pending++}", key, $"{f.name} {kind}，原表第 {a[0].Line} 行，新表第 {b[0].Line} 行");
                }
                changes.Add([key, kind, f.name, v1, v2,
                    oldSheet.Source, a[0].Line, newSheet.Source, b[0].Line]);
            }
            if (changed) edits++; else same++;
        }
        const string file = "表格差异.xlsx";
        BatchWorkbook.Write(stage, file, ["主键", "变化", "列名", "原值", "新值", "原表", "原表行", "新表", "新表行"], changes);
        Report(items, file);
        return $"新增 {adds} 行，移除 {removals} 行，修改 {edits} 行，未变 {same} 行，待核 {pending} 组。公式只比较原文。";
    }
}
