#!/usr/bin/env python3
"""Executable regression, property, statechart, and sensitivity suite for formal-builder-chains.

Consumed by `.agents/skills/formal-builder-chains/scripts/check regressions` and `tests/check.sh`.
Exits 0 only when full/linear TLC checks, /statechart renders, CLI error handling, stage-entry and
stage-persistence/monotonicity properties, and every sensitivity mutation pass across both
BuilderChains.tla and ResultOrderChains.tla.
"""

from __future__ import annotations

import argparse
import os
import re
import shutil
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class MutationCase:
    name: str
    tla: str
    cfg: str
    action: str
    kind: str  # "drop-guard" | "set-var" | "set-two-vars" | "replace-assign"
    expected_invariant: str
    var_updates: tuple[tuple[str, str], ...] = ()


MUTATIONS: tuple[MutationCase, ...] = (
    # BuilderChains.tla (entity Include/OrderBy + pre-select grouped OrderBy)
    MutationCase("drop-include-theninclude-guard", "BuilderChains.tla", "BuilderChains.cfg", "ThenIncludeTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-order-thenby-guard", "BuilderChains.tla", "BuilderChains.cfg", "ThenByTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-group-thenby-guard", "BuilderChains.tla", "BuilderChains.cfg", "GroupThenByTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-group-branch-thenby-guard", "BuilderChains.tla", "BuilderChains.cfg", "ContinueGrpOrdBranchTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("having-clobbers-saved-flag", "BuilderChains.tla", "BuilderChains.cfg", "GroupHavingKeepOrdered", "set-var", "NoSilentDrop", (("grpOrdFlag", "TRUE"),)),
    MutationCase("sibling-false-clobbers-saved-flag", "BuilderChains.tla", "BuilderChains.cfg", "SiblingGroupOrderByFalse", "set-var", "NoSilentDrop", (("grpOrdFlag", "TRUE"),)),
    MutationCase("sibling-true-clears-saved-flag", "BuilderChains.tla", "BuilderChains.cfg", "SiblingGroupOrderByTrue", "set-var", "NoOrphanContinuation", (("grpOrdFlag", "FALSE"),)),
    MutationCase("groupby-from-include-discards-grouped-primary", "BuilderChains.tla", "BuilderChains.cfg", "GroupByFromInclude", "set-var", "NoSilentDrop", (("grpOrdFlag", "TRUE"),)),
    MutationCase("groupby-from-order-discards-grouped-branch", "BuilderChains.tla", "BuilderChains.cfg", "GroupByFromOrder", "set-var", "NoSilentDrop", (("grpOrdBranchFlag", "TRUE"),)),
    MutationCase(
        "groupby-from-include-inherits-inc-flag",
        "BuilderChains.tla",
        "BuilderChains.cfg",
        "GroupByFromInclude",
        "set-two-vars",
        "NoOrphanContinuation",
        (("grpOrdFlag", "incFlag"), ("grpOrdBranchFlag", "incFlag")),
    ),
    MutationCase("groupby-plain-discards-grouped-primary", "BuilderChains.tla", "BuilderChains.cfg", "GroupBy", "set-var", "NoSilentDrop", (("grpOrdFlag", "TRUE"),)),
    MutationCase("linear-group-thenby-no-guard", "BuilderChains.tla", "LinearChains.cfg", "GroupThenByTrue", "drop-guard", "NoOrphanContinuation"),
    # ResultOrderChains.tla (staged Select/SelectMany OrderBy + post-select grouped OrderBy)
    MutationCase("drop-projected-thenby-guard", "ResultOrderChains.tla", "ResultOrderChains.cfg", "ProjectedThenByTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-projected-branch-thenby-guard", "ResultOrderChains.tla", "ResultOrderChains.cfg", "ContinueProjOrdBranchTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-grouped-result-thenby-guard", "ResultOrderChains.tla", "ResultOrderChains.cfg", "GroupedResultThenByTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("drop-grouped-result-branch-thenby-guard", "ResultOrderChains.tla", "ResultOrderChains.cfg", "ContinueGrpResOrdBranchTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("select-from-entity-discards-projected-primary", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SelectFromEntity", "set-var", "NoSilentDrop", (("projOrdFlag", "TRUE"),)),
    MutationCase("select-from-entity-inherits-entity-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SelectFromEntity", "set-two-vars", "NoOrphanContinuation", (("projOrdFlag", "entFlag"), ("projOrdBranchFlag", "entFlag"))),
    MutationCase("projected-order-false-clobbers-entity-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "ProjectedOrderByFalse", "set-var", "NoSilentDrop", (("entFlag", "TRUE"),)),
    MutationCase("projected-sibling-false-clobbers-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SiblingProjectedOrderByFalse", "set-var", "NoSilentDrop", (("projOrdFlag", "TRUE"),)),
    MutationCase("projected-sibling-true-clears-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SiblingProjectedOrderByTrue", "set-var", "NoOrphanContinuation", (("projOrdFlag", "FALSE"),)),
    MutationCase("projected-strip-clobbers-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "StripProjectedOrderKeepSaved", "set-var", "NoSilentDrop", (("projOrdFlag", "TRUE"),)),
    MutationCase("grouped-result-sibling-false-clobbers-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SiblingGroupedResultOrderByFalse", "set-var", "NoSilentDrop", (("grpResOrdFlag", "TRUE"),)),
    MutationCase("grouped-result-sibling-true-clears-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "SiblingGroupedResultOrderByTrue", "set-var", "NoOrphanContinuation", (("grpResOrdFlag", "FALSE"),)),
    MutationCase("grouped-result-strip-clobbers-saved-flag", "ResultOrderChains.tla", "ResultOrderChains.cfg", "StripGroupedResultKeepSaved", "set-var", "NoSilentDrop", (("grpResOrdFlag", "TRUE"),)),
    MutationCase("groupby1arg-from-entity-discards-grouped-result-branch", "ResultOrderChains.tla", "ResultOrderChains.cfg", "GroupBy1ArgFromEntity", "set-var", "NoSilentDrop", (("grpResOrdBranchFlag", "TRUE"),)),
    MutationCase("group-select-discards-projected-primary", "ResultOrderChains.tla", "ResultOrderChains.cfg", "GroupSelect", "set-var", "NoSilentDrop", (("projOrdFlag", "TRUE"),)),
    MutationCase("groupby2arg-from-entity-discards-grouped-result-primary", "ResultOrderChains.tla", "ResultOrderChains.cfg", "GroupBy2ArgFromEntity", "set-var", "NoSilentDrop", (("grpResOrdFlag", "TRUE"),)),
    MutationCase(
        "groupby2arg-from-entity-inherits-entity-flag",
        "ResultOrderChains.tla",
        "ResultOrderChains.cfg",
        "GroupBy2ArgFromEntity",
        "set-two-vars",
        "NoOrphanContinuation",
        (("grpResOrdFlag", "entFlag"), ("grpResOrdBranchFlag", "entFlag")),
    ),
    MutationCase("linear-projected-thenby-no-guard", "ResultOrderChains.tla", "LinearResultOrderChains.cfg", "ProjectedThenByTrue", "drop-guard", "NoOrphanContinuation"),
    MutationCase("linear-grouped-result-thenby-no-guard", "ResultOrderChains.tla", "LinearResultOrderChains.cfg", "GroupedResultThenByTrue", "drop-guard", "NoOrphanContinuation"),
)


def find_tla2tools() -> Path:
    env = os.environ.get("TLA2TOOLS")
    if env and Path(env).is_file():
        return Path(env)
    home = Path.home()
    candidates = [
        home / ".local" / "share" / "tlaplus" / "tla2tools.jar",
        *sorted((home / ".local" / "share" / "mise" / "installs" / "http-tla2tools").glob("*/tla2tools.jar")),
    ]
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    raise SystemExit("tla2tools.jar not found. Set TLA2TOOLS or install tla2tools 1.7.4.")


def find_statechart() -> Path:
    env = os.environ.get("SKILLFLOW_STATECHART")
    if env and Path(env).is_file():
        return Path(env)
    home = Path.home()
    candidates = [
        home / "Work" / "skillflow" / "skills" / "statechart" / "scripts" / "statechart",
    ]
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    raise SystemExit("statechart script not found. Set SKILLFLOW_STATECHART or install skillflow's statechart skill.")


def run_tlc(jar: Path, tla: Path, cfg: Path, metadir: Path) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [
            "java",
            "-XX:+UseParallelGC",
            "-cp",
            str(jar),
            "tlc2.TLC",
            "-workers",
            "1",
            "-metadir",
            str(metadir),
            "-config",
            str(cfg),
            str(tla),
        ],
        capture_output=True,
        text=True,
    )


def parse_action_block(text: str, action: str, module_name: str) -> tuple[int, int, str]:
    pattern = re.compile(rf"(?m)^{re.escape(action)} ==\n(?:[ \t]+.*\n)+")
    match = pattern.search(text)
    if not match:
        raise ValueError(f"action {action!r} not found in {module_name}")
    return match.start(), match.end(), match.group(0)


def parse_vars(text: str, module_name: str) -> list[str]:
    match = re.search(r"(?s)^vars == <<([^>]+)>>", text, re.MULTILINE)
    if not match:
        raise ValueError(f"vars tuple not found in {module_name}")
    return [v.strip() for v in match.group(1).split(",") if v.strip()]


def mutate_tla(text: str, case: MutationCase) -> str:
    start, end, block = parse_action_block(text, case.action, case.tla)
    if case.kind == "drop-guard":
        if "emitted == ~isDiscarded" not in block:
            raise ValueError(f"guard 'emitted == ~isDiscarded' not found in {case.action}")
        new_block = block.replace("emitted == ~isDiscarded", "emitted == TRUE", 1)
    elif case.kind == "replace-assign":
        new_block = block
        for name, expr in case.var_updates:
            assign_pat = re.compile(rf"(?m)^([ \t]*/\\\s+{re.escape(name)}'\s*=\s*).*$")
            if not assign_pat.search(new_block):
                raise ValueError(f"assignment for {name}' not found in {case.action}")
            new_block = assign_pat.sub(rf"\g<1>{expr}", new_block, count=1)
    elif case.kind in ("set-var", "set-two-vars"):
        all_vars = parse_vars(text, case.tla)
        updated_names = {name for name, _ in case.var_updates}
        assignments = "".join(f"    /\\ {name}' = {expr}\n" for name, expr in case.var_updates)
        if re.search(r"/\\\s+UNCHANGED\s+vars\b", block):
            remaining = [v for v in all_vars if v not in updated_names]
            replacement = assignments + f"    /\\ UNCHANGED <<{', '.join(remaining)}>>"
            new_block = re.sub(r"[ \t]*/\\\s+UNCHANGED\s+vars\b", replacement, block, count=1)
        else:
            unchanged_match = re.search(r"(?s)([ \t]*/\\\s+UNCHANGED\s+<<)([^>]+)(>>)", block)
            if not unchanged_match:
                raise ValueError(f"UNCHANGED clause not found in {case.action}")
            unchanged_vars = [v.strip() for v in unchanged_match.group(2).split(",") if v.strip()]
            missing = [name for name in updated_names if name not in unchanged_vars]
            if missing:
                raise ValueError(f"{case.action} already modifies {missing}; cannot inject clobber")
            remaining = [v for v in unchanged_vars if v not in updated_names]
            replacement = assignments + f"    /\\ UNCHANGED <<{', '.join(remaining)}>>"
            new_block = block[: unchanged_match.start()] + replacement + block[unchanged_match.end() :]
    else:
        raise ValueError(f"unknown mutation kind: {case.kind}")
    return text[:start] + new_block + text[end:]


def write_evidence(out_dir: Path | None, rel: str, content: str) -> None:
    if out_dir is None:
        return
    dest = out_dir / rel
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_text(content, encoding="utf-8")


def publish_generated_files(src_dir: Path, out_dir: Path | None, rel: str) -> None:
    if out_dir is None or not src_dir.is_dir():
        return
    dest_dir = out_dir / rel
    dest_dir.mkdir(parents=True, exist_ok=True)
    for generated in src_dir.iterdir():
        if generated.is_file():
            shutil.copy2(generated, dest_dir / generated.name)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run formal-builder-chains regression suite.")
    parser.add_argument("--spec-dir", type=Path, help="Path to spec/ directory (defaults to this skill's spec/).")
    parser.add_argument("--out", type=Path, help="Optional directory to capture evidence artifacts.")
    args = parser.parse_args(argv)

    script_dir = Path(__file__).resolve().parent
    check_script = script_dir / "check"
    spec_dir = (args.spec_dir or (script_dir.parent / "spec")).resolve()
    out_dir = args.out.resolve() if args.out else None
    if out_dir is not None:
        out_dir.mkdir(parents=True, exist_ok=True)

    jar = find_tla2tools()
    statechart_bin = find_statechart()

    builder_tla = spec_dir / "BuilderChains.tla"
    builder_full_cfg = spec_dir / "BuilderChains.cfg"
    builder_linear_cfg = spec_dir / "LinearChains.cfg"
    builder_view = spec_dir / "BuilderChains.view.mjs"

    result_tla = spec_dir / "ResultOrderChains.tla"
    result_full_cfg = spec_dir / "ResultOrderChains.cfg"
    result_linear_cfg = spec_dir / "LinearResultOrderChains.cfg"
    result_view = spec_dir / "ResultOrderChains.view.mjs"

    models = (
        ("full", builder_tla, builder_full_cfg, builder_view),
        ("linear", builder_tla, builder_linear_cfg, builder_view),
        ("result-full", result_tla, result_full_cfg, result_view),
        ("result-linear", result_tla, result_linear_cfg, result_view),
    )

    failures: list[str] = []
    summary_lines: list[str] = []

    def record(ok: bool, label: str, detail: str) -> None:
        prefix = "ok" if ok else "FAIL"
        line = f"{prefix}: {label}: {detail}"
        print(line)
        summary_lines.append(line)
        if not ok:
            failures.append(line)

    with tempfile.TemporaryDirectory(prefix="formal-builder-chains-reg.") as tmp_str:
        tmp = Path(tmp_str)

        # 1. Clean full & linear TLC runs (both modules)
        for label, tla_path, cfg, _ in models:
            if not tla_path.is_file() or not cfg.is_file():
                record(False, f"tlc-{label}", f"missing {tla_path.name} or {cfg.name}")
                continue
            res = run_tlc(jar, tla_path, cfg, tmp / f"clean-{label}")
            combined = res.stdout + res.stderr
            write_evidence(out_dir, f"check-{label}.txt", combined)
            m = re.search(r"(\d+) states generated, (\d+) distinct states found", combined)
            counts = f"{m.group(2)} distinct states, {int(m.group(1)) - 1} transitions" if m else "counts not parsed"
            ok = res.returncode == 0 and "No error has been found." in combined and m is not None
            record(ok, f"tlc-{label}", f"exit={res.returncode}, {counts}")

        # 2. Invalid CLI mode check
        inv = subprocess.run([str(check_script), "invalid"], capture_output=True, text=True)
        write_evidence(out_dir, "invalid-mode.txt", f"stdout:\n{inv.stdout}\nstderr:\n{inv.stderr}\nexit={inv.returncode}\n")
        ok = inv.returncode == 2 and inv.stdout == "" and "Usage:" in inv.stderr
        record(ok, "cli-invalid-mode", f"exit={inv.returncode}, stderr={inv.stderr.strip()!r}")

        # 3. /statechart renders (both modules & configs, within 500-state budget, readable labels)
        for label, tla_path, cfg, view_path in models:
            if not tla_path.is_file() or not cfg.is_file() or not view_path.is_file():
                record(False, f"statechart-{label}", f"missing {tla_path.name}, {cfg.name}, or {view_path.name}")
                continue
            sc_tmp = tmp / f"statechart-{label}"
            res = subprocess.run(
                [str(statechart_bin), str(tla_path), "--config", str(cfg), "--view", str(view_path), "--out", str(sc_tmp)],
                capture_output=True,
                text=True,
            )
            publish_generated_files(sc_tmp, out_dir, f"statechart-{label}")
            chart_file = sc_tmp / "chart.mmd"
            report_file = sc_tmp / "report.md"
            chart_text = chart_file.read_text(encoding="utf-8") if chart_file.is_file() else ""
            report_text = report_file.read_text(encoding="utf-8") if report_file.is_file() else ""
            bad_labels = [tok for tok in ("undefined", "ﬂ°°38¶ß") if tok in chart_text]
            ok = (
                res.returncode == 0
                and chart_file.is_file()
                and "stateDiagram-v2" in chart_text
                and "Rules that break" not in report_text
                and not bad_labels
            )
            first_line = next((ln for ln in report_text.splitlines() if ln.startswith("TLC reached")), res.stderr.strip())
            record(ok, f"statechart-{label}", f"exit={res.returncode}, {first_line}, bad_labels={bad_labels}")

        tla_texts: dict[str, str] = {}
        for tla_path in (builder_tla, result_tla):
            if tla_path.is_file():
                tla_texts[tla_path.name] = tla_path.read_text(encoding="utf-8")

        # 4. Separate GroupBy entry check on BuilderChains.tla (rejects 39aebb1)
        builder_text = tla_texts.get("BuilderChains.tla", "")
        entry_logs: list[str] = []
        for mode, cfg, expected_s2, expected_s3 in (
            ("full", builder_full_cfg, "GroupBy", "GroupOrderByTrue"),
            ("linear", builder_linear_cfg, "LinearGroupBy", "LinearGroupOrderByTrue"),
        ):
            case_dir = tmp / f"groupby-entry-{mode}"
            case_dir.mkdir()
            aug_tla = case_dir / "BuilderChains.tla"
            aug_cfg = case_dir / cfg.name
            if "hasGroupBy" not in builder_text:
                entry_logs.append(f"[{mode}] FAIL: hasGroupBy variable missing (collapsed GroupBy + OrderBy)\n")
                record(False, f"groupby-entry-{mode}", "hasGroupBy variable missing")
                continue

            # 4a. Shortest path to grpOrdState /= "none" must pass through GroupBy first
            aug_text = builder_text.replace("\n====", '\nBeforeGroupedOrder == grpOrdState = "none"\n\n====', 1)
            aug_tla.write_text(aug_text, encoding="utf-8")
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT BeforeGroupedOrder\n", encoding="utf-8")
            res = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-bgo")
            combined = res.stdout + res.stderr
            entry_logs.append(f"=== BeforeGroupedOrder ({mode}) exit={res.returncode} ===\n{combined}\n")
            s2 = re.search(r"State 2: <([A-Za-z0-9_]+)\b", combined)
            s3 = re.search(r"State 3: <([A-Za-z0-9_]+)\b", combined)
            path_ok = (
                res.returncode == 12
                and "Invariant BeforeGroupedOrder is violated." in combined
                and s2 is not None
                and s3 is not None
                and s2.group(1) == expected_s2
                and s3.group(1) == expected_s3
            )
            record(
                path_ok,
                f"groupby-entry-trace-{mode}",
                f"exit={res.returncode}, state2={s2.group(1) if s2 else None}, state3={s3.group(1) if s3 else None}",
            )

            # 4b. GroupedNeedsGroupBy invariant must hold
            aug_text2 = builder_text.replace(
                "\n====",
                '\nGroupedNeedsGroupBy == (~hasGroupBy) => (grpOrdState = "none" /\\ grpOrdBranchState = "none")\n\n====',
                1,
            )
            aug_tla.write_text(aug_text2, encoding="utf-8")
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT GroupedNeedsGroupBy\n", encoding="utf-8")
            res2 = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-gng")
            combined2 = res2.stdout + res2.stderr
            entry_logs.append(f"=== GroupedNeedsGroupBy ({mode}) exit={res2.returncode} ===\n{combined2}\n")
            record(res2.returncode == 0 and "No error has been found." in combined2, f"grouped-needs-groupby-{mode}", f"exit={res2.returncode}")
        write_evidence(out_dir, "groupby-entry.txt", "\n".join(entry_logs))

        # 5. Persistent grouping stage property on BuilderChains.tla (rejects 3dbee5b linear regression)
        persist_logs: list[str] = []
        for mode, cfg in (("full", builder_full_cfg), ("linear", builder_linear_cfg)):
            if "hasGroupBy" not in builder_text:
                persist_logs.append(f"[{mode}] FAIL: hasGroupBy variable missing\n")
                record(False, f"group-plan-persists-{mode}", "hasGroupBy variable missing")
                continue
            case_dir = tmp / f"persist-{mode}"
            case_dir.mkdir()
            aug_tla = case_dir / "BuilderChains.tla"
            aug_cfg = case_dir / cfg.name
            aug_tla.write_text(
                builder_text.replace("\n====", "\nGroupPlanPersists == [][hasGroupBy => hasGroupBy']_vars\n\n====", 1),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nPROPERTY GroupPlanPersists\n", encoding="utf-8")
            res = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m")
            combined = res.stdout + res.stderr
            persist_logs.append(f"=== GroupPlanPersists ({mode}) exit={res.returncode} ===\n{combined}\n")
            record(res.returncode == 0 and "No error has been found." in combined, f"group-plan-persists-{mode}", f"exit={res.returncode}")
        write_evidence(out_dir, "group-plan-persists.txt", "\n".join(persist_logs))

        # 6. Stage-entry and monotonicity properties on ResultOrderChains.tla
        result_text = tla_texts.get("ResultOrderChains.tla", "")
        res_stage_logs: list[str] = []
        for mode, cfg, expected_proj_entry, expected_proj_ord, expected_2arg, expected_1arg, expected_select, expected_ord, shorthand_actions in (
            (
                "full",
                result_full_cfg,
                "SelectOrSelectMany",
                "ProjectedOrderByTrue",
                "GroupBy2Arg",
                "GroupBy1Arg",
                "GroupSelect",
                "GroupedResultOrderByTrue",
                ("GroupBy2Arg", "GroupBy2ArgFromEntity"),
            ),
            (
                "linear",
                result_linear_cfg,
                "LinearSelect",
                "LinearProjectedOrderByTrue",
                "LinearGroupBy2Arg",
                "LinearGroupBy1Arg",
                "LinearGroupSelect",
                "LinearGroupedResultOrderByTrue",
                ("LinearGroupBy2Arg",),
            ),
        ):
            if "grpStage" not in result_text or "projStage" not in result_text or not cfg.is_file():
                res_stage_logs.append(f"[{mode}] FAIL: ResultOrderChains.tla, projStage, or grpStage missing\n")
                record(False, f"result-stage-checks-{mode}", "ResultOrderChains.tla, projStage, or grpStage missing")
                continue

            case_dir = tmp / f"result-stage-{mode}"
            case_dir.mkdir()
            aug_tla = case_dir / "ResultOrderChains.tla"
            aug_cfg = case_dir / cfg.name

            # 6a. Shortest path to projOrdState /= "none" passes through Select/SelectMany then post-projection OrderBy
            aug_tla.write_text(
                result_text.replace("\n====", '\nBeforeProjectedOrder == projOrdState = "none"\n\n====', 1),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT BeforeProjectedOrder\n", encoding="utf-8")
            res_proj = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-bpo")
            combined_proj = res_proj.stdout + res_proj.stderr
            res_stage_logs.append(f"=== BeforeProjectedOrder ({mode}) exit={res_proj.returncode} ===\n{combined_proj}\n")
            s2_p = re.search(r"State 2: <([A-Za-z0-9_]+)\b", combined_proj)
            s3_p = re.search(r"State 3: <([A-Za-z0-9_]+)\b", combined_proj)
            ok_proj = (
                res_proj.returncode == 12
                and "Invariant BeforeProjectedOrder is violated." in combined_proj
                and s2_p is not None
                and s3_p is not None
                and s2_p.group(1) == expected_proj_entry
                and s3_p.group(1) == expected_proj_ord
            )
            record(
                ok_proj,
                f"projected-order-entry-{mode}",
                f"exit={res_proj.returncode}, state2={s2_p.group(1) if s2_p else None}, state3={s3_p.group(1) if s3_p else None}",
            )

            # 6b. Post-projection OrderBy cannot exist before projStage = "projected"
            aug_tla.write_text(
                result_text.replace(
                    "\n====",
                    '\nProjectedOrderNeedsSelect == (projStage /= "projected") => (projOrdState = "none" /\\ projOrdBranchState = "none")\n\n====',
                    1,
                ),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT ProjectedOrderNeedsSelect\n", encoding="utf-8")
            res_preq = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-pons")
            combined_preq = res_preq.stdout + res_preq.stderr
            res_stage_logs.append(f"=== ProjectedOrderNeedsSelect ({mode}) exit={res_preq.returncode} ===\n{combined_preq}\n")
            record(
                res_preq.returncode == 0 and "No error has been found." in combined_preq,
                f"projected-order-needs-select-{mode}",
                f"exit={res_preq.returncode}",
            )

            # 6c. Projected stage transition is monotonic: "none" -> "projected"
            aug_tla.write_text(
                result_text.replace(
                    "\n====",
                    '\nProjStageMonotonic == [][projStage = "projected" => projStage\' = "projected"]_vars\n\n====',
                    1,
                ),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nPROPERTY ProjStageMonotonic\n", encoding="utf-8")
            res_pmono = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-pmono")
            combined_pmono = res_pmono.stdout + res_pmono.stderr
            res_stage_logs.append(f"=== ProjStageMonotonic ({mode}) exit={res_pmono.returncode} ===\n{combined_pmono}\n")
            record(
                res_pmono.returncode == 0 and "No error has been found." in combined_pmono,
                f"proj-stage-monotonic-{mode}",
                f"exit={res_pmono.returncode}",
            )

            # 6d. Shortest path to grpResOrdState /= "none" passes through 2-arg GroupBy then post-select OrderBy
            aug_tla.write_text(
                result_text.replace("\n====", '\nBeforeGroupedResultOrder == grpResOrdState = "none"\n\n====', 1),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT BeforeGroupedResultOrder\n", encoding="utf-8")
            res = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-bgro")
            combined = res.stdout + res.stderr
            res_stage_logs.append(f"=== BeforeGroupedResultOrder ({mode}) exit={res.returncode} ===\n{combined}\n")
            s2 = re.search(r"State 2: <([A-Za-z0-9_]+)\b", combined)
            s3 = re.search(r"State 3: <([A-Za-z0-9_]+)\b", combined)
            ok_2arg = (
                res.returncode == 12
                and "Invariant BeforeGroupedResultOrder is violated." in combined
                and s2 is not None
                and s3 is not None
                and s2.group(1) == expected_2arg
                and s3.group(1) == expected_ord
            )
            record(
                ok_2arg,
                f"grouped-result-entry-2arg-{mode}",
                f"exit={res.returncode}, state2={s2.group(1) if s2 else None}, state3={s3.group(1) if s3 else None}",
            )

            # 6b. With 2-arg shorthand disabled, shortest path to grpResOrdState /= "none" must pass through
            #     1-arg GroupBy -> Select -> post-select OrderBy (catches broken Select stage advancement)
            no_2arg_text = result_text
            for action in shorthand_actions:
                a_start, a_end, _ = parse_action_block(no_2arg_text, action, "ResultOrderChains.tla")
                no_2arg_text = no_2arg_text[:a_start] + f"{action} ==\n    FALSE\n\n" + no_2arg_text[a_end:]
            aug_tla.write_text(
                no_2arg_text.replace("\n====", '\nBeforeGroupedResultOrder == grpResOrdState = "none"\n\n====', 1),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT BeforeGroupedResultOrder\n", encoding="utf-8")
            res_1arg = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-1arg")
            combined_1arg = res_1arg.stdout + res_1arg.stderr
            res_stage_logs.append(f"=== BeforeGroupedResultOrder 1-arg ({mode}) exit={res_1arg.returncode} ===\n{combined_1arg}\n")
            s2_1arg = re.search(r"State 2: <([A-Za-z0-9_]+)\b", combined_1arg)
            s3_1arg = re.search(r"State 3: <([A-Za-z0-9_]+)\b", combined_1arg)
            s4_1arg = re.search(r"State 4: <([A-Za-z0-9_]+)\b", combined_1arg)
            ok_1arg = (
                res_1arg.returncode == 12
                and "Invariant BeforeGroupedResultOrder is violated." in combined_1arg
                and s2_1arg is not None
                and s3_1arg is not None
                and s4_1arg is not None
                and s2_1arg.group(1) == expected_1arg
                and s3_1arg.group(1) == expected_select
                and s4_1arg.group(1) == expected_ord
            )
            record(
                ok_1arg,
                f"grouped-result-entry-1arg-{mode}",
                f"exit={res_1arg.returncode}, state2={s2_1arg.group(1) if s2_1arg else None}, state3={s3_1arg.group(1) if s3_1arg else None}, state4={s4_1arg.group(1) if s4_1arg else None}",
            )

            # 6c. Post-select grouped OrderBy cannot exist before grpStage = "selected"
            aug_tla.write_text(
                result_text.replace(
                    "\n====",
                    '\nGroupedResultNeedsSelect == (grpStage /= "selected") => (grpResOrdState = "none" /\\ grpResOrdBranchState = "none")\n\n====',
                    1,
                ),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nINVARIANT GroupedResultNeedsSelect\n", encoding="utf-8")
            res_req = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-grns")
            combined_req = res_req.stdout + res_req.stderr
            res_stage_logs.append(f"=== GroupedResultNeedsSelect ({mode}) exit={res_req.returncode} ===\n{combined_req}\n")
            record(
                res_req.returncode == 0 and "No error has been found." in combined_req,
                f"grouped-result-needs-select-{mode}",
                f"exit={res_req.returncode}",
            )

            # 6d. Grouped stage transitions are monotonic: "none" -> "grouped" -> "selected" (or "none" -> "selected")
            aug_tla.write_text(
                result_text.replace(
                    "\n====",
                    '\nGroupStageMonotonic == [][(grpStage = "grouped" => grpStage\' \\in {"grouped", "selected"}) /\\ (grpStage = "selected" => grpStage\' = "selected")]_vars\n\n====',
                    1,
                ),
                encoding="utf-8",
            )
            aug_cfg.write_text(cfg.read_text(encoding="utf-8").rstrip() + "\nPROPERTY GroupStageMonotonic\n", encoding="utf-8")
            res_mono = run_tlc(jar, aug_tla, aug_cfg, case_dir / "m-mono")
            combined_mono = res_mono.stdout + res_mono.stderr
            res_stage_logs.append(f"=== GroupStageMonotonic ({mode}) exit={res_mono.returncode} ===\n{combined_mono}\n")
            record(
                res_mono.returncode == 0 and "No error has been found." in combined_mono,
                f"group-stage-monotonic-{mode}",
                f"exit={res_mono.returncode}",
            )
        write_evidence(out_dir, "result-stage-checks.txt", "\n".join(res_stage_logs))

        # 7. Sensitivity mutations on actual actions (both modules)
        sens_logs: list[str] = []
        for case in MUTATIONS:
            tla_text = tla_texts.get(case.tla)
            cfg_src = spec_dir / case.cfg
            if tla_text is None or not cfg_src.is_file():
                sens_logs.append(f"=== {case.name} ===\nMISSING {case.tla} or {case.cfg}\n")
                record(False, f"mutation-{case.name}", f"missing {case.tla} or {case.cfg}")
                continue
            case_dir = tmp / f"mut-{case.name}"
            case_dir.mkdir()
            mut_tla = case_dir / case.tla
            mut_cfg = case_dir / case.cfg
            try:
                mutated = mutate_tla(tla_text, case)
            except ValueError as err:
                sens_logs.append(f"=== {case.name} ===\nMUTATION SETUP FAILED: {err}\n")
                record(False, f"mutation-{case.name}", str(err))
                continue
            mut_tla.write_text(mutated, encoding="utf-8")
            shutil.copy2(cfg_src, mut_cfg)
            res = run_tlc(jar, mut_tla, mut_cfg, case_dir / "m")
            combined = res.stdout + res.stderr
            sens_logs.append(f"=== {case.name} ({case.tla} / {case.cfg}, expect {case.expected_invariant}) exit={res.returncode} ===\n{combined}\n")
            violated = re.search(r"Error: Invariant (\w+) is violated\.", combined)
            actual = violated.group(1) if violated else None
            ok = res.returncode == 12 and actual == case.expected_invariant
            record(ok, f"mutation-{case.name}", f"exit={res.returncode}, violated={actual}, expected={case.expected_invariant}")
        write_evidence(out_dir, "sensitivity.txt", "\n".join(sens_logs))

    write_evidence(out_dir, "summary.txt", "\n".join(summary_lines) + "\n")
    if failures:
        print(f"\nFAILED: {len(failures)} regression check(s) failed.", file=sys.stderr)
        return 1
    print(f"\nPASSED: all {len(summary_lines)} formal regression checks passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
