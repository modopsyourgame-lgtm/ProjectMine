---
name: project-projectmine-context
description: "How the user runs ProjectMine sessions — multi-machine, spec-first, decisions pre-delegated"
metadata:
  node_type: memory
  type: project
  originSessionId: 8816822c-e354-4afd-bc73-373dcc353666
  modified: 2026-09-27T15:26:38.537Z
---

ProjectMine (C:\Unity\ProjectMine) is a solo Unity mining-automation prototype. The user (SUL,
jonghoon12150410@gmail.com) works on it from more than one computer, moving the git repo between
machines and resuming Claude Code sessions cold each time — CLAUDE.md is written so a fresh session
on a new machine can pick up the exact same workflow (test runner, SPEC/DEVLOG conventions) without
re-explaining anything.

**Why this matters:** the user's task prompts for this project are usually large, pre-thought-out
specs pasted in one block (feature scope, confirmed premises, an explicit "판단해라" list of
implementation decisions delegated to Claude, an explicit "만들지 말 것" exclusion list, and an
explicit short list of the *only* things to ask the user about — usually subjective/playtest-only
judgments that can't be answered before the feature is built and played). This is already the
project's own version of a brainstorming/requirements pass done outside the chat.

**How to apply:** Don't re-run a full interactive brainstorming/clarifying-questions pass on these —
read SPEC.md + recent DEVLOG.md entries for precedent, resolve the delegated decisions using existing
in-repo precedent (reuse existing pricing/rule patterns, don't invent new mechanics beyond what's
asked), write the resolved design straight into SPEC.md (that file *is* this project's spec of
record — CLAUDE.md already says so), implement, verify per CLAUDE.md's split (Claude verifies
numbers/tests/logs; the user is only asked the pre-named subjective/feel questions, and only after
the feature is playable). See [[feedback_copy_paste_format]] for how to format anything meant to be
copied elsewhere.
