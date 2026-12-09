#!/usr/bin/env bash
# Merges the upstream branch into this fork's branch and pushes it only when the fork's
# checks pass. A conflict or a failing check is handed to Claude Code (when a token is set)
# with FORK.md as its guide; whatever stays unresolved becomes a pull request.
#
# Environment:
#   UPSTREAM_URL   upstream clone URL
#   BRANCH         branch to sync (same name upstream and here)
#   CHECK_CMD      build and test command; the merge is pushed only when it passes
#   GH_TOKEN       for pull requests (gh)
#   GH_REPO        the fork, owner/name (defaults to GITHUB_REPOSITORY); without it no pull request is touched
#   ANTHROPIC_API_KEY or CLAUDE_CODE_OAUTH_TOKEN   optional, enables the resolver
#   PUSH_RESOLVED  "true" (default) pushes a merge the resolver fixed and checks passed
#                  straight to BRANCH; "false" opens a pull request for it instead
set -euo pipefail

: "${UPSTREAM_URL:?}" "${BRANCH:?}" "${CHECK_CMD:?}"
PUSH_RESOLVED="${PUSH_RESOLVED:-true}"
LOG_DIR="${RUNNER_TEMP:-/tmp}/sync-upstream"
mkdir -p "$LOG_DIR"

git remote add upstream "$UPSTREAM_URL" 2>/dev/null || git remote set-url upstream "$UPSTREAM_URL"
git fetch --quiet upstream "$BRANCH"
UPSTREAM_SHA=$(git rev-parse "upstream/$BRANCH")
SHORT_SHA=$(git rev-parse --short "$UPSTREAM_SHA")
PR_BRANCH="sync/upstream-$BRANCH-$UPSTREAM_SHA"
# gh would otherwise pick the remote named upstream as the base repository
export GH_REPO="${GH_REPO:-${GITHUB_REPOSITORY:-}}"

can_use_prs() { command -v gh >/dev/null && [ -n "${GH_TOKEN:-}" ] && [ -n "$GH_REPO" ]; }

close_stale_prs() {
  can_use_prs || return 0
  gh pr list --state open --json number,headRefName \
    --jq '.[] | select(.headRefName | startswith("sync/upstream-")) | "\(.number)\t\(.headRefName)"' |
  while IFS=$'\t' read -r num head; do
    if git merge-base --is-ancestor "${head##*-}" HEAD 2>/dev/null; then
      gh pr close "$num" --delete-branch --comment "These upstream changes are merged into \`$BRANCH\`."
    fi
  done
}

run_checks() {
  echo "::group::$CHECK_CMD"
  if bash -c "$CHECK_CMD" >"$LOG_DIR/check.log" 2>&1; then
    echo "::endgroup::"
    return 0
  fi
  tail -n 200 "$LOG_DIR/check.log"
  echo "::endgroup::"
  return 1
}

merging() { git rev-parse -q --verify MERGE_HEAD >/dev/null; }

resolver_available() {
  [ -n "${ANTHROPIC_API_KEY:-}" ] || [ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ]
}

resolve_with_claude() {
  local situation="$1"
  command -v claude >/dev/null || npm install --global --silent @anthropic-ai/claude-code
  local prompt
  prompt="You are maintaining a fork. $situation

Read FORK.md first: it lists which files are the fork's own and how fork code hooks into
upstream code. Then:
- Keep both upstream's change and the fork's behavior. Upstream code stays as upstream wrote it;
  fork logic belongs in the fork's own files, reached through one-line hooks.
- When upstream changed an API the fork calls, adapt the fork side to it.
- Never delete or weaken a test to make it pass. A test that upstream added and that contradicts
  a deliberate fork behavior listed in FORK.md may be skipped with a one-line reason.
- Run \`$CHECK_CMD\` until it passes.
- Do not commit, push or run any git command that changes history. Leave the result in the
  working tree. Update FORK.md if a hook moved.
Finish with a short summary of what you changed and why."
  claude -p "$prompt" --dangerously-skip-permissions --max-turns 150 >"$LOG_DIR/resolver.md" 2>&1 || true
  cat "$LOG_DIR/resolver.md"
}

open_pr() {
  local title="$1" body="$2"
  git push --force --quiet origin "HEAD:refs/heads/$PR_BRANCH"
  if ! can_use_prs; then
    echo "Pushed $PR_BRANCH; no GH_REPO/GH_TOKEN to open a pull request: $title"
    return 0
  fi
  existing=$(gh pr list --head "$PR_BRANCH" --state open --json number --jq '.[0].number // empty')
  if [ -n "$existing" ]; then
    gh pr edit "$existing" --title "$title" --body "$body"
  else
    gh pr create --base "$BRANCH" --head "$PR_BRANCH" --title "$title" --body "$body"
  fi
}

if git merge-base --is-ancestor "$UPSTREAM_SHA" HEAD; then
  echo "Already contains upstream $SHORT_SHA."
  close_stale_prs
  exit 0
fi

UPSTREAM_NAME="${UPSTREAM_URL#https://github.com/}"
MESSAGE="chore: sync with upstream ${UPSTREAM_NAME%.git}@$BRANCH ($SHORT_SHA)"
state=clean
if git merge --no-ff --no-edit -m "$MESSAGE" "upstream/$BRANCH"; then
  if run_checks; then
    git push --quiet origin "HEAD:$BRANCH"
    echo "synced=true" >>"${GITHUB_OUTPUT:-/dev/null}"
    close_stale_prs
    exit 0
  fi
  state=failing
else
  state=conflict
fi

if resolver_available; then
  if [ "$state" = conflict ]; then
    resolve_with_claude "Merging upstream/$BRANCH ($SHORT_SHA) into $BRANCH stopped with conflicts (git status shows them)."
  else
    resolve_with_claude "Upstream/$BRANCH ($SHORT_SHA) merged into $BRANCH without conflicts, but \`$CHECK_CMD\` fails. Its output is in $LOG_DIR/check.log."
  fi
  if ! git grep -qE '^(<<<<<<<|>>>>>>>) ' -- . && run_checks; then
    git add -A
    if merging; then git commit --quiet --no-edit -m "$MESSAGE"; else git commit --quiet --amend --no-edit; fi
    if [ "$PUSH_RESOLVED" = true ]; then
      git push --quiet origin "HEAD:$BRANCH"
      echo "synced=true" >>"${GITHUB_OUTPUT:-/dev/null}"
      echo "### Upstream sync resolved by Claude Code" >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
      cat "$LOG_DIR/resolver.md" >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
      close_stale_prs
      exit 0
    fi
    open_pr "chore: sync with upstream $SHORT_SHA (resolved, checks pass)" \
      "Claude Code resolved this upstream sync and the checks pass.

$(cat "$LOG_DIR/resolver.md")"
    exit 0
  fi
fi

# Left for a person: the merge as far as it got, conflict markers included.
git add -A
if merging; then git commit --quiet --no-edit -m "$MESSAGE (unresolved)"
elif ! git diff --cached --quiet; then git commit --quiet --amend --no-edit; fi
open_pr "chore: sync with upstream $SHORT_SHA (needs a hand)" \
  "Merging upstream \`$SHORT_SHA\` into \`$BRANCH\` needs a person: $state$(resolver_available && echo ", and Claude Code could not get the checks to pass" || echo ", and no resolver token is set").

\`git grep -n '<<<<<<<'\` lists any conflict left. Fix it on this branch, run \`$CHECK_CMD\`, then merge.
FORK.md says where the fork hooks into upstream code."
exit 1
