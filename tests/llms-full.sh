#!/usr/bin/env bash
# Deterministic regression test for scripts/generate-llms-full.py:
# 1. Generates docs/llms-full.txt in exact docs/llms.txt section/page order, omitting Optional,
#    stripping YAML front matter, preserving internal horizontal rules, normalizing CRLF to LF,
#    stripping self-links from the preamble, and working from any working directory.
# 2. Detects drift when a linked page or docs/llms.txt changes or docs/llms-full.txt is missing,
#    without mutating or creating docs/llms-full.txt.
# 3. Fails non-destructively (leaving any existing docs/llms-full.txt byte-for-byte unchanged) on
#    missing targets, unsupported external URLs, self-links, path traversal, escaping symlinks,
#    unclosed YAML front matter, duplicate entries, empty manifests, and missing docs/llms.txt.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
GEN="$ROOT/scripts/generate-llms-full.py"
TMP=$(mktemp -d "${TMPDIR:-/tmp}/llms-full-test.XXXXXX")
trap 'rm -rf -- "$TMP"' EXIT

fail() {
  echo "FAIL: $*" >&2
  exit 1
}

assert_file_equals() {
  local expected="$1"
  local actual="$2"
  local label="$3"
  if ! cmp -s "$expected" "$actual"; then
    echo "FAIL: $label (file bytes changed)" >&2
    diff -u "$expected" "$actual" >&2 || true
    exit 1
  fi
}

make_valid_fixture() {
  local dir="$1"
  mkdir -p "$dir/docs/features" "$dir/docs/related"

  cat > "$dir/docs/llms.txt" <<'EOF'
# SampleLib

> Sample summary for agents.

Packages: `SampleLib`.

Full single-file reference: [llms-full.txt](https://bandoyer.github.io/OpenSpecification/llms-full.txt) (every section below except `Optional`, inlined in order).

## Start here

- [Package readme](https://github.com/bandoyer/OpenSpecification/blob/main/readme-sample.md): quick reference.
- [Quick Start](https://bandoyer.github.io/OpenSpecification/start.html): first steps.

## Features

- [Alpha](https://bandoyer.github.io/OpenSpecification/features/alpha.html): alpha feature.

## Optional

- [Changelog](https://github.com/bandoyer/OpenSpecification/blob/main/CHANGELOG.md): optional changelog.
- [Related](https://bandoyer.github.io/OpenSpecification/related/info.html): optional page.
- [External](https://example.com/external-repo): external link allowed in Optional.
EOF

  # CRLF input with an internal horizontal rule and no front matter.
  printf 'Intro line.\r\n\r\n---\r\n\r\n## Details\r\n\r\nBody after rule.\r\n' > "$dir/readme-sample.md"

  cat > "$dir/docs/start.md" <<'EOF'
---
layout: default
title: Quick Start
nav_order: 1
---

# Quick Start

Install the package.
EOF

  cat > "$dir/docs/features/alpha.md" <<'EOF'
---
layout: default
title: Alpha
grand_parent: Features
---

# Alpha

Before rule.

---

After rule.
EOF

  cat > "$dir/CHANGELOG.md" <<'EOF'
# Changelog

OPTIONAL_CHANGELOG_SENTINEL
EOF

  cat > "$dir/docs/related/info.md" <<'EOF'
---
title: Related
---

# Related OPTIONAL_SENTINEL
EOF
}

run_expect_fail_unchanged() {
  local label="$1"
  local dir="$2"
  local expected_pattern="$3"
  shift 3

  local sentinel="$TMP/sentinel-$label.txt"
  local out="$dir/docs/llms-full.txt"
  mkdir -p "$dir/docs"
  printf 'EXISTING SENTINEL %s\n' "$label" > "$out"
  cp "$out" "$sentinel"

  local stderr_file="$TMP/stderr-$label.txt"
  if python3 "$GEN" --root "$dir" "$@" >"$TMP/stdout-$label.txt" 2>"$stderr_file"; then
    fail "$label: expected non-zero exit, got 0"
  fi

  assert_file_equals "$sentinel" "$out" "$label"

  if ! grep -Eqi "$expected_pattern" "$stderr_file"; then
    echo "FAIL: $label: stderr did not match /$expected_pattern/:" >&2
    cat "$stderr_file" >&2
    exit 1
  fi
}

echo "1. Generate, --check, idempotence, ordering, Optional omission, front matter, CRLF, external cwd"
FIX="$TMP/valid"
make_valid_fixture "$FIX"

# Invoke from outside the repository root (/tmp).
gen_out=$(cd /tmp && python3 "$GEN" --root "$FIX")
echo "$gen_out" | grep -q "3 pages across 2 sections" || fail "unexpected generate stdout: $gen_out"

check_out=$(cd /tmp && python3 "$GEN" --check --root "$FIX")
echo "$check_out" | grep -q "3 pages across 2 sections" || fail "unexpected --check stdout: $check_out"

cp "$FIX/docs/llms-full.txt" "$TMP/first-gen.txt"
(cd /tmp && python3 "$GEN" --root "$FIX") >/dev/null
assert_file_equals "$TMP/first-gen.txt" "$FIX/docs/llms-full.txt" "idempotent regeneration"

python3 - "$FIX/docs/llms-full.txt" <<'PY'
import pathlib, sys

raw = pathlib.Path(sys.argv[1]).read_bytes()
assert b"\r" not in raw, "CRLF leaked into docs/llms-full.txt"
text = raw.decode("utf-8")
assert text.startswith("# SampleLib\n"), f"unexpected start: {text[:40]!r}"
assert text.endswith("\n"), "missing trailing newline"
assert "Full single-file reference:" not in text, "preamble self-link should be omitted"
assert "Generated from `docs/llms.txt`" in text, "missing generated note"
assert "OPTIONAL_SENTINEL" not in text, "Optional page leaked"
assert "OPTIONAL_CHANGELOG_SENTINEL" not in text, "Optional GitHub blob CHANGELOG leaked"
assert "CHANGELOG.md" not in text, "Optional CHANGELOG URL leaked"
assert "external-repo" not in text, "Optional external URL leaked"
assert "layout: default" not in text, "YAML front matter leaked (layout)"
assert "nav_order: 1" not in text, "YAML front matter leaked (nav_order)"
assert "grand_parent: Features" not in text, "YAML front matter leaked (grand_parent)"

p1 = text.index("Section: Start here\nTitle: Package readme\nSource: https://github.com/bandoyer/OpenSpecification/blob/main/readme-sample.md")
p2 = text.index("Section: Start here\nTitle: Quick Start\nSource: https://bandoyer.github.io/OpenSpecification/start.html")
p3 = text.index("Section: Features\nTitle: Alpha\nSource: https://bandoyer.github.io/OpenSpecification/features/alpha.html")
assert p1 < p2 < p3, "entries out of docs/llms.txt order"

assert "Intro line.\n\n---\n\n## Details" in text, "CRLF normalization or internal --- rule broken in readme-sample.md"
assert "Before rule.\n\n---\n\nAfter rule." in text, "internal --- rule broken in alpha.md"
PY

echo "2. Drift detection on linked page edit, docs/llms.txt edit, and missing docs/llms-full.txt"
cp "$FIX/docs/features/alpha.md" "$TMP/alpha.orig.md"
printf '\nExtra drift line.\n' >> "$FIX/docs/features/alpha.md"
if python3 "$GEN" --check --root "$FIX" >"$TMP/drift-page.out" 2>"$TMP/drift-page.err"; then
  fail "page edit drift: expected --check to exit non-zero"
fi
assert_file_equals "$TMP/first-gen.txt" "$FIX/docs/llms-full.txt" "page edit drift left output untouched"
grep -q "scripts/generate-llms-full.py" "$TMP/drift-page.err" || fail "page edit drift stderr missing regen command"
cp "$TMP/alpha.orig.md" "$FIX/docs/features/alpha.md"

cp "$FIX/docs/llms.txt" "$TMP/llms.orig.txt"
sed -i 's/Sample summary for agents\./Changed summary for agents./' "$FIX/docs/llms.txt"
if python3 "$GEN" --check --root "$FIX" >"$TMP/drift-manifest.out" 2>"$TMP/drift-manifest.err"; then
  fail "manifest edit drift: expected --check to exit non-zero"
fi
assert_file_equals "$TMP/first-gen.txt" "$FIX/docs/llms-full.txt" "manifest edit drift left output untouched"
grep -q "scripts/generate-llms-full.py" "$TMP/drift-manifest.err" || fail "manifest edit drift stderr missing regen command"
cp "$TMP/llms.orig.txt" "$FIX/docs/llms.txt"

rm -f "$FIX/docs/llms-full.txt"
if python3 "$GEN" --check --root "$FIX" >"$TMP/drift-missing.out" 2>"$TMP/drift-missing.err"; then
  fail "missing output: expected --check to exit non-zero"
fi
[[ ! -e "$FIX/docs/llms-full.txt" ]] || fail "missing output: --check must not create docs/llms-full.txt"
grep -q "scripts/generate-llms-full.py" "$TMP/drift-missing.err" || fail "missing output stderr missing regen command"

echo "3. Non-destructive failure paths"
# (a) Missing target file
D="$TMP/fail-missing-target"
make_valid_fixture "$D"
rm -f "$D/docs/features/alpha.md"
run_expect_fail_unchanged "missing-target" "$D" "alpha\.md|missing"

# (b) Unsupported external URL in non-Optional section
D="$TMP/fail-external-url"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Outside](https://example.com/outside.html): not local.
EOF
run_expect_fail_unchanged "external-url" "$D" "unsupported|example\.com"

# (c) Self-link to docs/llms-full.txt (GitHub blob and Pages URL)
D="$TMP/fail-self-full"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Full](https://github.com/bandoyer/OpenSpecification/blob/main/docs/llms-full.txt): self.
EOF
run_expect_fail_unchanged "self-llms-full-blob" "$D" "self-referential|llms-full\.txt"

D="$TMP/fail-self-full-pages"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Full](https://bandoyer.github.io/OpenSpecification/llms-full.txt): self.
EOF
run_expect_fail_unchanged "self-llms-full-pages" "$D" "self-referential|llms-full\.txt"

# (d) Self-link to docs/llms.txt
D="$TMP/fail-self-llms"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Map](https://github.com/bandoyer/OpenSpecification/blob/main/docs/llms.txt): self.
EOF
run_expect_fail_unchanged "self-llms" "$D" "self-referential|llms\.txt"

# (e) Path traversal via ..
D="$TMP/fail-traversal"
make_valid_fixture "$D"
printf 'SECRET\n' > "$TMP/secret.md"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Escape](https://github.com/bandoyer/OpenSpecification/blob/main/../secret.md): escape.
EOF
run_expect_fail_unchanged "path-traversal" "$D" "traversal|escape|invalid path|\.\."

# (f) Symlink escaping repo root
D="$TMP/fail-symlink"
make_valid_fixture "$D"
ln -s "$TMP/secret.md" "$D/docs/escape.md"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [SymlinkEscape](https://bandoyer.github.io/OpenSpecification/escape.html): escape.
EOF
run_expect_fail_unchanged "symlink-escape" "$D" "outside|escape|repo root"

# (g) Unclosed YAML front matter
D="$TMP/fail-unclosed-fm"
make_valid_fixture "$D"
cat > "$D/docs/start.md" <<'EOF'
---
title: Broken
# Never closed
EOF
run_expect_fail_unchanged "unclosed-front-matter" "$D" "unclosed.*front matter|start\.md"

# (h) Missing docs/llms.txt
D="$TMP/fail-missing-manifest"
mkdir -p "$D/docs"
run_expect_fail_unchanged "missing-manifest" "$D" "missing.*llms\.txt|docs/llms\.txt"

# (i) Duplicate target in non-Optional sections
D="$TMP/fail-duplicate"
make_valid_fixture "$D"
cat >> "$D/docs/llms.txt" <<'EOF'

## Extensions

- [Alpha again](https://bandoyer.github.io/OpenSpecification/features/alpha.html): duplicate.
EOF
run_expect_fail_unchanged "duplicate-entry" "$D" "duplicate|alpha\.md"

# (j) Zero non-Optional entries
D="$TMP/fail-empty"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Optional

- [External](https://example.com/only-optional): ignored.
EOF
run_expect_fail_unchanged "zero-entries" "$D" "no non-Optional"

# (k) Unrecognized non-empty lines in non-Optional sections (ordered list / bare link) fail loudly
D="$TMP/fail-ordered-list"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

1. [Ordered](https://bandoyer.github.io/OpenSpecification/start.html): not an unordered bullet.
EOF
run_expect_fail_unchanged "ordered-list-entry" "$D" "unrecognized entry|docs/llms\.txt:5"

D="$TMP/fail-bare-link"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

[Bare](https://bandoyer.github.io/OpenSpecification/start.html): missing bullet.
EOF
run_expect_fail_unchanged "bare-link-entry" "$D" "unrecognized entry|docs/llms\.txt:5"

# (l) Percent-encoded path traversal (%2e%2e)
D="$TMP/fail-encoded-traversal"
make_valid_fixture "$D"
cat > "$D/docs/llms.txt" <<'EOF'
# Sample

## Start here

- [Escape](https://github.com/bandoyer/OpenSpecification/blob/main/%2e%2e/secret.md): escape.
EOF
run_expect_fail_unchanged "encoded-traversal" "$D" "traversal|invalid path"

echo "4. Review regressions: trailing-ws/YAML-list front matter, */+tab bullets, and %20-encoded paths"
D="$TMP/review-regressions"
mkdir -p "$D/docs"
printf -- '--- \nlayout: default\ntitle: OpenWS\ntags:\n- paging\n- filtering\n"subtitle": Quoted\nnav title: Spaced\n---\n\n# OpenWS\n\nOpen body.\n' > "$D/docs/open-ws.md"
printf -- '---\nlayout: default\ntitle: CloseWS\n--- \n\n# CloseWS\n\nKEEP-ME before rule\n\n---\n\nAfter rule.\n' > "$D/docs/close-ws.md"
printf 'Correct guide body.\n' > "$D/docs/Usage Guide.md"
printf 'Other guide body.\n' > "$D/docs/Usage%20Guide.md"
printf 'Tab bullet body.\n' > "$D/docs/tab-bullet.md"
printf '# Sample\n\n## Start here\n\n* [OpenWS](https://bandoyer.github.io/OpenSpecification/open-ws.html): opening ws.\n- [CloseWS](https://bandoyer.github.io/OpenSpecification/close-ws.html): closing ws.\n+\t[TabBullet](https://bandoyer.github.io/OpenSpecification/tab-bullet.html): tab after plus.\n- [Guide](https://github.com/bandoyer/OpenSpecification/blob/main/docs/Usage%%20Guide.md): encoded space.\n' > "$D/docs/llms.txt"

reg_out=$(python3 "$GEN" --root "$D")
echo "$reg_out" | grep -q "4 pages across 1 sections" || fail "review regressions stdout: $reg_out"
python3 "$GEN" --check --root "$D" >/dev/null
python3 - "$D/docs/llms-full.txt" <<'PY'
import pathlib, sys
text = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8")
assert "layout: default" not in text, "front matter leaked on trailing-ws/YAML-list delimiter"
assert "- paging" not in text and "nav title:" not in text, "YAML list/spaced key leaked"
assert "Title: OpenWS" in text and "Open body." in text, "* bullet or YAML list front matter failed"
assert "KEEP-ME before rule\n\n---\n\nAfter rule." in text, "closing ws dropped body before horizontal rule"
assert "Title: TabBullet" in text and "Tab bullet body." in text, "+\\t bullet was skipped"
assert "Correct guide body." in text and "Other guide body." not in text, "%20 decoding picked wrong file"
PY

echo "PASS: all llms-full tests passed"
