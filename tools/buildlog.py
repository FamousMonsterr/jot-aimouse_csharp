"""Prints distinct error/warning lines of a dotnet build (feed the build output on stdin).
Usage: dotnet build ... 2>&1 | python tools/buildlog.py [--all]"""
import re
import sys

seen = set()
summary = ""
for line in sys.stdin:
    if re.search(r"\b(error|warning)\b", line) and " [" in line:
        text = line.split(" [")[0].strip()
        text = re.sub(r"C:\\Users\\famou\\AiMouseDictation\\(?:src|checks)\\AiMouseDictation\.(?:App|Core|Checks)\\", "", text)
        if text not in seen:
            seen.add(text)
    if re.search(r"(Ошибок|errors)\b", line) and ":" in line:
        summary = line.strip()
for text in sorted(seen):
    print(text)
print(summary)
