#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""文本润色 audit 工具 v4（TEXT_POLISH_PLAN §四 / LOCALIZATION_PLAN 收口判据）
用法: python text_audit.py <工程根目录>
报告:
  1. 缺失键    - 代码调用了 WildeText.Get/PimpText.Get/WildeLoc.T/GetLocalized 但 CSV 没有该键
  2. 重复键    - 同键多行(官方解析后行覆盖前行, 必须保持唯一)
  3. 孤儿键    - CSV 有该键但代码从未调用
  4. 占位符提示- CSV 值含 {N} 的键清单, 人工核对调用实参数量
  5. 硬编码残留- 源码中残留含中文字面量(排除 Debug.Log 白名单行), 含 \n 转义多行串
零依赖, Python 3.8+。
v3 变更(2026-11-26): 修复 v1 cjk 正则漏检含反斜杠转义(\n/\")的多行台词串(开发侧 08:06 指出);
                     新增重复键检测与占位符提示。
"""
import sys, os, re, glob
from bisect import bisect_right

CALL_RE = re.compile(r'\b(?:WildeText\.Get|PimpText\.Get|WildeLoc\.T|GetLocalized)\s*\(\s*(?:"([^"]+)"|ModEntry\.ModId,\s*"([^"]+)")')
# 匹配含反斜杠转义(\n \")的完整字符串字面量, 再在其中找 CJK
CJK_RE = re.compile(r'"((?:[^"\\\n]|\\.)*[\u4e00-\u9fff](?:[^"\\\n]|\\.)*)"')
PH_RE = re.compile(r'\{(\d)\}')
DEBUG_RE = re.compile(r'Debug\.Log|LogWarning|LogError')

def load_keys(root):
    keys, dups = {}, []
    for f in glob.glob(os.path.join(root, 'Localization', '*.csv')):
        locale = os.path.splitext(os.path.basename(f))[0]
        for ln in open(f, encoding='utf-8-sig', errors='replace'):
            ln = ln.strip('\ufeff').rstrip('\r\n')
            if not ln or ln.lstrip().startswith('#') or ',' not in ln:
                continue
            key, _, val = ln.partition(',')
            key = key.strip()
            if not key:
                continue
            if key in keys and locale in keys[key]:
                dups.append('%s: %s (后行覆盖前行)' % (locale, key))
            keys.setdefault(key, {})[locale] = val
    return keys, dups

def scan_code(root):
    used, literals = {}, []
    for f in glob.glob(os.path.join(root, 'src', '**', '*.cs'), recursive=True):
        base = os.path.basename(f)
        with open(f, encoding='utf-8-sig', errors='replace') as source:
            lines = source.readlines()
        offsets = []
        offset = 0
        for line in lines:
            offsets.append(offset)
            offset += len(line)
        for match in CALL_RE.finditer(''.join(lines)):
            line_number = bisect_right(offsets, match.start())
            if lines[line_number - 1].lstrip().startswith('//'):
                continue
            key = match.group(1) or match.group(2)
            used.setdefault(key, []).append('%s:%d' % (base, line_number))
        for i, ln in enumerate(lines, 1):
            if DEBUG_RE.search(ln):
                continue
            if ln.lstrip().startswith('//'):
                continue
            for m in CJK_RE.finditer(ln):
                literals.append((base, i, m.group(1)[:60]))
    return used, literals

def placeholder_report(keys, used):
    out = []
    for k, locs in sorted(used.items()):
        if k not in keys:
            continue
        for locale, val in keys[k].items():
            idx = [int(x) for x in PH_RE.findall(val)]
            if idx:
                out.append('%s [%s] 最大占位 {%d}  调用: %s' % (k, locale, max(idx), locs[0]))
    return out

def main():
    root = sys.argv[1] if len(sys.argv) > 1 else '.'
    files = sorted(os.path.basename(f) for f in glob.glob(os.path.join(root, 'Localization', '*.csv')))
    keys, dups = load_keys(root)
    used, literals = scan_code(root)
    missing = {k: v for k, v in used.items() if k not in keys}
    orphan = sorted(k for k in keys if k not in used)

    print('CSV 键总数: %d  (文件: %s)' % (len(keys), ', '.join(files) or '无'))
    print('代码调用键: %d' % len(used))
    print()
    print('== 缺失键 (代码用了, CSV 没有) ==')
    for k, v in sorted(missing.items()):
        print('  %-40s  <- %s' % (k, ', '.join(v[:3])))
    if not missing: print('  (无)')
    print()
    print('== 重复键 (官方后行覆盖, 必须唯一) ==')
    for d in dups: print('  %s' % d)
    if not dups: print('  (无)')
    print()
    print('== 孤儿键 (CSV 有, 代码不用; 润色批次可先行) ==')
    for k in orphan: print('  %s' % k)
    if not orphan: print('  (无)')
    print()
    pr = placeholder_report(keys, used)
    print('== 占位符提示 (需人工核对实参数量, 共 %d) ==' % len(pr))
    for p in pr[:40]: print('  %s' % p)
    if not pr: print('  (无)')
    print()
    print('== 硬编码中文残留 (非 Debug 白名单, 共 %d) ==' % len(literals))
    for f, i, t in literals:
        print('  %s:%d  "%s"' % (f, i, t))
    print()
    ok = not missing and not dups
    print('AUDIT %s (缺失键/重复键必须清零; 孤儿键与占位符为人工核对项)' % ('PASS' if ok else 'FAIL'))
    return 0 if ok else 1

if __name__ == '__main__':
    sys.exit(main())
