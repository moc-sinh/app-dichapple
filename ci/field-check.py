"""Field check helper for ci/keyboard-smoke.sh.

setup  GROUP_DIR   turns the check on for the next keyboard launch
report GROUP_DIR   prints what the keyboard found, and its typing log of the reads and replacements

The keyboard puts drafts into the host's text view, reads each back in full and runs Dịch on it with
a canned answer (KeyboardViewController.startFieldCheckIfAsked). A line starts with PASS when the
draft was read whole and the field held the translation afterwards. All eight passed on the first
run (iOS simulator, 23 December 2026) and have to pass; a draft added later is only reported until
it is added to MUST.
"""
import os
import plistlib
import sys

MUST = ("một đoạn", "đoạn dài", "hai đoạn", "dòng trống", "xuống dòng cuối", "emoji", "thẻ @", "một đoạn, đọc trước",
        "dòng trống 2", "dòng trống 3", "dòng trống, đọc trước")


def prefs_path(group_dir):
    return os.path.join(group_dir, "Library/Preferences/group.com.mocsinh.dichapple.plist")


def load(group_dir):
    with open(prefs_path(group_dir), "rb") as f:
        return plistlib.load(f)


def setup(group_dir):
    values = load(group_dir)
    values["fieldCheck"] = True
    values["autoTranslateCopied"] = False
    values.pop("fieldCheckResult", None)
    with open(prefs_path(group_dir), "wb") as f:
        plistlib.dump(values, f, fmt=plistlib.FMT_BINARY)
    print("field check on")


def report(group_dir, whole_log=None):
    values = load(group_dir)
    result = values.get("fieldCheckResult", "")
    print(result or "no result")
    if whole_log:
        # Everything the keyboard logged, each report of the field included ("ô …|…").
        with open(whole_log, "w", encoding="utf-8") as f:
            f.write("\n".join(values.get("typingLog", [])) + "\n")
    log = [line for line in values.get("typingLog", []) if "\u25a4" in line or "\u21c4" in line]
    if log:
        print("The keyboard's log of reads and replacements:")
        for line in log[-60:]:
            print("   ", line)
    failures = [] if result else ["the keyboard wrote no result"]
    for line in result.splitlines():
        if line.startswith("PASS "):
            continue
        name = line[5:].split(" (", 1)[0]
        if name in MUST:
            failures.append(line)
        else:
            print(f"::warning::Field check: {line}")
    # A field read twice passes, and is worth a look.
    for line in result.splitlines():
        if line.startswith("PASS ") and "đọc lại ô" in line:
            print(f"::warning::Field check, read twice: {line[5:].split(' (', 1)[0]}")
    for failure in failures:
        print(f"::error::Field check: {failure}")
    return 1 if failures else 0


if __name__ == "__main__":
    if sys.argv[1] == "setup":
        setup(sys.argv[2])
    else:
        sys.exit(report(sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else None))
