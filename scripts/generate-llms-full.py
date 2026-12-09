#!/usr/bin/env python3
"""Generate and drift-check docs/llms-full.txt from docs/llms.txt.

Reads docs/llms.txt, resolves every link in its non-Optional sections to a local
repository file in exact manifest order, strips leading YAML front matter, and
writes docs/llms-full.txt atomically with LF line endings.

Usage:
  python3 scripts/generate-llms-full.py [--root <repo>]
  python3 scripts/generate-llms-full.py --check [--root <repo>]
"""

from __future__ import annotations

import argparse
import difflib
import os
import re
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path
from urllib.parse import unquote

GITHUB_BLOB_PREFIX = "https://github.com/bandoyer/OpenSpecification/blob/main/"
PAGES_PREFIX = "https://bandoyer.github.io/OpenSpecification/"
LINK_RE = re.compile(r"^[-*+] \[([^\]]+)\]\(([^)]+)\)(?::\s*.*)?$")
FRONT_MATTER_OPEN_RE = re.compile(r"^---[ \t]*$")
FRONT_MATTER_CLOSE_RE = re.compile(r"^(?:---|\.\.\.)[ \t]*$")
FRONT_MATTER_KEY_RE = re.compile(r"^[A-Za-z0-9_.-]+[ \t]*:")


class GenerationError(Exception):
    """Raised when docs/llms.txt or a referenced source file is invalid."""


@dataclass(frozen=True)
class ManifestEntry:
    section: str
    title: str
    url: str
    source_path: Path
    rel_display: str


def normalize_newlines(text: str) -> str:
    return text.replace("\r\n", "\n").replace("\r", "\n")


def validate_relative_path(raw_rel: str, section: str, title: str, url: str) -> Path:
    if not raw_rel or "\x00" in raw_rel or "\\" in raw_rel or "#" in raw_rel or "?" in raw_rel:
        raise GenerationError(
            f"invalid path in section '{section}' ('{title}'): {url}"
        )
    if raw_rel.startswith("/"):
        raise GenerationError(
            f"invalid absolute path in section '{section}' ('{title}'): {url}"
        )
    decoded_parts: list[str] = []
    for raw_part in raw_rel.split("/"):
        if not raw_part:
            raise GenerationError(
                f"path traversal or empty segment in section '{section}' ('{title}'): {url}"
            )
        part = unquote(raw_part)
        if part in ("", ".", "..") or "/" in part or "\\" in part or "\x00" in part:
            raise GenerationError(
                f"path traversal or invalid path segment in section '{section}' ('{title}'): {url}"
            )
        decoded_parts.append(part)
    return Path(*decoded_parts)


def resolve_url_to_path(
    root_resolved: Path, section: str, title: str, url: str
) -> tuple[Path, str]:
    if url.startswith(GITHUB_BLOB_PREFIX):
        raw_rel = url[len(GITHUB_BLOB_PREFIX) :]
        rel_path = validate_relative_path(raw_rel, section, title, url)
        candidate = root_resolved / rel_path
    elif url.startswith(PAGES_PREFIX):
        raw_sub = url[len(PAGES_PREFIX) :]
        if raw_sub in ("llms-full.txt", "llms.txt"):
            raise GenerationError(
                f"self-referential link in section '{section}' ('{title}'): {url}"
            )
        if raw_sub == "":
            rel_path = Path("docs", "index.md")
        else:
            sub_rel = validate_relative_path(raw_sub, section, title, url)
            if sub_rel.suffix == ".html":
                rel_path = Path("docs") / sub_rel.with_suffix(".md")
            elif sub_rel.suffix == ".md":
                rel_path = Path("docs") / sub_rel
            else:
                raise GenerationError(
                    f"unsupported Pages URL extension in section '{section}' ('{title}'): {url}"
                )
        candidate = root_resolved / rel_path
    else:
        raise GenerationError(
            f"unsupported URL in section '{section}' ('{title}'): {url}"
        )

    llms_path = (root_resolved / "docs" / "llms.txt").resolve()
    llms_full_path = (root_resolved / "docs" / "llms-full.txt").resolve()
    candidate_resolved = candidate.resolve()

    if not candidate_resolved.is_relative_to(root_resolved):
        raise GenerationError(
            f"resolved path escapes repo root in section '{section}' ('{title}'): {url}"
        )
    if candidate_resolved in (llms_path, llms_full_path):
        raise GenerationError(
            f"self-referential link in section '{section}' ('{title}'): {url}"
        )
    if not candidate.is_file():
        raise GenerationError(
            f"missing source file '{rel_path.as_posix()}' for '{title}' ({url})"
        )

    return candidate_resolved, rel_path.as_posix()


def parse_manifest(root_resolved: Path) -> tuple[list[str], list[ManifestEntry]]:
    manifest_path = root_resolved / "docs" / "llms.txt"
    if not manifest_path.is_file():
        raise GenerationError(f"missing docs/llms.txt at {manifest_path}")
    if not manifest_path.resolve().is_relative_to(root_resolved):
        raise GenerationError(f"docs/llms.txt escapes repo root: {manifest_path}")

    raw_text = normalize_newlines(manifest_path.read_text(encoding="utf-8"))
    lines = raw_text.split("\n")

    preamble: list[str] = []
    entries: list[ManifestEntry] = []
    seen_urls: set[str] = set()
    seen_paths: set[Path] = set()
    current_section: str | None = None

    for lineno, line in enumerate(lines, start=1):
        if line.startswith("## "):
            current_section = line[3:].strip()
            continue

        if current_section is None:
            if "llms-full.txt" in line:
                continue
            preamble.append(line)
            continue

        if current_section.casefold() == "optional":
            continue

        stripped = line.strip()
        if not stripped:
            continue

        match = LINK_RE.match(line)
        if not match:
            if stripped.startswith(("- ", "* ", "+ ")):
                raise GenerationError(
                    f"malformed link bullet in docs/llms.txt:{lineno}: {line}"
                )
            continue

        title = match.group(1).strip()
        url = match.group(2).strip()

        if url in seen_urls:
            raise GenerationError(
                f"duplicate URL in docs/llms.txt:{lineno}: {url}"
            )
        source_path, rel_display = resolve_url_to_path(
            root_resolved, current_section, title, url
        )
        if source_path in seen_paths:
            raise GenerationError(
                f"duplicate target file '{rel_display}' in docs/llms.txt:{lineno}: {url}"
            )

        seen_urls.add(url)
        seen_paths.add(source_path)
        entries.append(
            ManifestEntry(
                section=current_section,
                title=title,
                url=url,
                source_path=source_path,
                rel_display=rel_display,
            )
        )

    if not entries:
        raise GenerationError("no non-Optional entries found in docs/llms.txt")

    # Collapse redundant blank lines caused by omitting the llms-full.txt pointer line.
    cleaned_preamble: list[str] = []
    for line in preamble:
        if not line.strip():
            if cleaned_preamble and cleaned_preamble[-1] != "":
                cleaned_preamble.append("")
        else:
            cleaned_preamble.append(line)
    while cleaned_preamble and cleaned_preamble[-1] == "":
        cleaned_preamble.pop()

    return cleaned_preamble, entries


def strip_front_matter(text: str, rel_display: str) -> str:
    normalized = normalize_newlines(text)
    lines = normalized.split("\n")
    if lines and FRONT_MATTER_OPEN_RE.match(lines[0]):
        closing_idx: int | None = None
        for idx in range(1, len(lines)):
            if FRONT_MATTER_CLOSE_RE.match(lines[idx]):
                closing_idx = idx
                break
        if closing_idx is None:
            raise GenerationError(f"unclosed YAML front matter in {rel_display}")
        for fm_lineno, fm_line in enumerate(lines[1:closing_idx], start=2):
            if not fm_line.strip():
                continue
            if fm_line[0].isspace() or fm_line.startswith("#"):
                continue
            if not FRONT_MATTER_KEY_RE.match(fm_line):
                raise GenerationError(
                    f"invalid or unclosed YAML front matter in {rel_display} (line {fm_lineno})"
                )
        lines = lines[closing_idx + 1 :]
    return "\n".join(lines).strip("\n")


def render_llms_full(root_resolved: Path) -> tuple[bytes, list[ManifestEntry], list[str]]:
    preamble, entries = parse_manifest(root_resolved)

    sections: list[str] = []
    for entry in entries:
        if entry.section not in sections:
            sections.append(entry.section)

    parts: list[str] = []
    if preamble:
        parts.append("\n".join(preamble))
    parts.append(
        "Generated from `docs/llms.txt` (excluding `Optional`). "
        "Do not edit by hand; run `python3 scripts/generate-llms-full.py`."
    )

    for entry in entries:
        body = strip_front_matter(
            entry.source_path.read_text(encoding="utf-8"), entry.rel_display
        )
        header = (
            f"---\n\n"
            f"Section: {entry.section}\n"
            f"Title: {entry.title}\n"
            f"Source: {entry.url}"
        )
        parts.append(f"{header}\n\n{body}" if body else header)

    rendered = "\n\n".join(parts) + "\n"
    return rendered.encode("utf-8"), entries, sections


def write_atomic(output_path: Path, data: bytes) -> None:
    tmp_path: str | None = None
    try:
        with tempfile.NamedTemporaryFile(
            mode="wb",
            dir=output_path.parent,
            prefix=".llms-full.",
            suffix=".tmp",
            delete=False,
        ) as tmp_file:
            tmp_path = tmp_file.name
            tmp_file.write(data)
        os.chmod(tmp_path, 0o644)
        os.replace(tmp_path, output_path)
    except Exception:
        if tmp_path is not None:
            try:
                os.unlink(tmp_path)
            except OSError:
                pass
        raise


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Generate or drift-check docs/llms-full.txt from docs/llms.txt."
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Verify docs/llms-full.txt matches generated output without modifying it.",
    )
    parser.add_argument(
        "--root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Repository root directory (default: parent of scripts/).",
    )
    args = parser.parse_args(argv)

    root_resolved = args.root.resolve()
    output_path = root_resolved / "docs" / "llms-full.txt"

    try:
        expected_bytes, entries, sections = render_llms_full(root_resolved)
    except GenerationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 1

    summary = f"{len(entries)} pages across {len(sections)} sections: {', '.join(sections)}"

    if args.check:
        if not output_path.is_file():
            print(
                f"error: docs/llms-full.txt is missing at {output_path}; "
                "run: python3 scripts/generate-llms-full.py",
                file=sys.stderr,
            )
            return 1

        actual_bytes = output_path.read_bytes()
        if actual_bytes != expected_bytes:
            actual_lines = actual_bytes.decode("utf-8", errors="replace").splitlines(keepends=True)
            expected_lines = expected_bytes.decode("utf-8").splitlines(keepends=True)
            diff_lines = list(
                difflib.unified_diff(
                    actual_lines,
                    expected_lines,
                    fromfile="docs/llms-full.txt (actual)",
                    tofile="docs/llms-full.txt (expected)",
                    n=2,
                )
            )
            print(
                "error: docs/llms-full.txt is out of date with docs/llms.txt or its linked pages; "
                "run: python3 scripts/generate-llms-full.py",
                file=sys.stderr,
            )
            for line in diff_lines[:40]:
                sys.stderr.write(line)
            if len(diff_lines) > 40:
                print(
                    f"... ({len(diff_lines) - 40} more diff lines omitted)",
                    file=sys.stderr,
                )
            return 1

        print(f"ok: docs/llms-full.txt is up to date ({summary})")
        return 0

    if output_path.is_file() and output_path.read_bytes() == expected_bytes:
        print(f"ok: docs/llms-full.txt unchanged ({summary})")
        return 0

    write_atomic(output_path, expected_bytes)
    print(f"wrote: docs/llms-full.txt ({summary})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
