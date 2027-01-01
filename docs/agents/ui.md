# UI changes — usability is part of done

Any change to a screen (pane, dialog, settings, detached window, pane-header button, context menu, viewer HTML) goes
through the project skill `ui-usability` (`.claude/skills/ui-usability/SKILL.md`): before coding a new screen, an entry
point move, or removing/hiding/merging an existing feature, write the user's step script and get agreement; build to
its rules (labels say what the thing is, state and an exit are visible, Controls.xaml styles, `Fs*` tokens, palette
keys, keyboard path); then verify before handing over — `tools/ui/Test-XamlChanges.ps1` (static), `tools/ViewHarness`
(renders a view in every theme × font size and flags clipped text, unstyled buttons, overflow, low contrast; read
every PNG), and the real app driven along the script **inside Windows Sandbox** with `tools/ui/LoomoSandbox.psm1`
(`LoomoUi.psm1` SendInput clicks/keys + screenshots run in the guest, so the human's screen and input are left alone). The same goes for
checking a bug fix in the real app. What the sandbox can't show (Claude Code link, IME, multi-monitor/DPI, GPU, LSP servers) is listed in the skill. Report what was verified and what the human still needs to look at; "未確認" alone is not a report.
