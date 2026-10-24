---
name: feedback-copy-paste-format
description: Work reports (작업 보고) must be one copy-pasteable block, ready to paste straight into Claude
metadata:
  node_type: memory
  type: feedback
  originSessionId: 8816822c-e354-4afd-bc73-373dcc353666
  modified: 2026-09-27T15:54:15.560Z
---

**Rule, stated explicitly by the user twice (a standing rule, "항시" = always):** "작업 보고를 할 때는
클로드에 바로 붙여넣을 수 있게 한방에 복사 가능한 형태로 보낸다" — when giving a **work/task report**
(status update, completion summary, what-changed report), send it as ONE single block the user can
select-all/copy in a single action and paste directly into another Claude (Code) session.

**Why:** First said mid-task while I was deep in a large multi-file feature build (2d-1: 자동 판매기 /
정밀 컨베이어 in ProjectMine), then repeated more precisely as a named rule ("규칙을 정한다") specifically
about 작업 보고. Fits this user's workflow of moving/continuing work across machines and sessions (see
[project_projectmine_context](project_projectmine_context.md)) — a report shaped for copy-paste can be
handed to a different Claude session as context without reformatting.

**How to apply:** Whenever I deliver a work report — "here's what I did", a completion summary, a
DEVLOG-style recap, a handoff of current state — wrap the whole thing as a single fenced block (not
prose broken up with headers a copy would mangle). This is broader than the original "reusable
content" framing: it specifically covers work reports, every time, not just when the user asks for
something copy-pasteable. Applies across projects, not just ProjectMine.
