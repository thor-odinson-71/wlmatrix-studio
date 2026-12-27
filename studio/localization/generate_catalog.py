#!/usr/bin/env python3
"""Regenerate the checked-in C# catalogue from the single translator-editable TSV."""
from pathlib import Path
import csv, json, re, hashlib, sys

base = Path(__file__).resolve().parent
destination = base.parent / "src/MatrixStudio.Core/StudioText.Catalog.cs"

def property_name(key, en):
    prefix = ''.join(w.capitalize() for w in re.findall(r'[A-Za-z0-9]+', key)[:5])
    return 'Text' + prefix + '_' + hashlib.sha256(key.encode()).hexdigest()[:8]

def rows():
    data = list(csv.reader((base/'strings.tsv').open(encoding='utf-8'), delimiter='\t'))[1:]
    keys = set()
    for row in data:
        if len(row) != 3 or not all(v for v in row) or row[0] in keys:
            raise ValueError(f"Invalid translation row: {row}")
        keys.add(row[0])
        placeholders = [sorted(re.findall(r'\{\d+\}', v)) for v in row]
        if placeholders[0] != placeholders[1] or placeholders[0] != placeholders[2]:
            raise ValueError(f"Mismatched placeholders: {row}")
    return data

def generate():
    data = rows()
    lines = ['// Generated from localization/strings.tsv. Edit the TSV and regenerate.',
             'namespace MatrixStudio.Core;', '', 'public static partial class StudioText', '{',
             '    private static readonly IReadOnlyDictionary<string, (string En, string Es)> Catalogue =',
             '        new Dictionary<string, (string En, string Es)>(StringComparer.Ordinal)', '        {']
    for de,en,es in data:
        q=lambda s:json.dumps(s,ensure_ascii=False)
        lines.append(f'            [{q(de)}] = ({q(en)}, {q(es)}),')
    lines += ['        };', '']
    for de,en,es in data:
        if not re.search(r'\{\d+\}', de):
            p=property_name(de,en)
            lines.append(f'    public static string {p} => T({json.dumps(de,ensure_ascii=False)});')
    lines += ['}', '']
    destination.write_text('\n'.join(lines),encoding='utf-8')
    print(f"Generated {len(data)} entries.")

if __name__ == '__main__': generate()
