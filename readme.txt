====================================================================
 AuraTxt v3.4
 A portable, highly customizable AI text assistant for Windows
====================================================================

Highlight any text, anywhere on screen, and a small action bar pops
up near your cursor. One click translates it, proofreads it, sums
it up, drafts a reply, or sends it to any AI model you configure.

--------------------------------------------------------------------
WHAT YOU GET
--------------------------------------------------------------------
- Instant trigger: drag-select or double-click text in any app
- 4 built-in free models, no API key needed: Google Translate,
  Youdao Dictionary, WordReference, and Oxford Learner's Dictionary
- Connect any OpenAI-compatible or Gemini API for custom AI actions
- Interactive window: type an instruction, get AI output (email
  replies, grading, drafting, etc.)
- Global hotkeys for any action, no mouse needed
- Text-to-speech, Google search, Light & Dark themes plus six accent themes
- Fully portable: everything lives next to AuraTxt.exe
- Game-safe: automatically skips selection-capture in fullscreen
  apps, so it won't inject Ctrl+C into a game (configurable in
  auracfg's General Settings)
- Force popup: double-tap a key combo of your choice (e.g. F1,
  Ctrl+F1) to force the action bar for the current selection, for
  apps where automatic capture is unreliable (off by default, set
  in auracfg's General Settings)
- Clipboard history: press Ctrl+` to see your recent copies (25 by
  default); press 0-9 to paste one instantly, Enter to paste with
  formatting, Shift+Enter as plain text, or click the search box to
  filter. History is restored on the next launch (saved encrypted,
  next to the exe). On by default; toggle it and change the hotkey,
  size, and plain-text key in auracfg's General Settings
- Snippet tabs: keep frequently used text in tabs on the right edge
  of the clipboard history window. Each tab is a plain .txt file in
  the snippets folder next to the exe (one snippet per line, \n for
  a line break); edit it in any editor or in the window itself.
  Snippets are numbered and pasted with 0-9 just like the history;
  click a snippet's "..." button or right-click it to insert, move,
  edit, or delete; Ctrl+drag a snippet to reorder it. Right-click
  a tab to add, move, open, rename, or delete it. Pasting a
  snippet also puts it at the top of your history
- Auto-close on unfocus: optionally close result windows as soon as
  you click anywhere else (off by default, set in auracfg's General
  Settings; pinned windows stay open)
- Auto-update check on startup (toggle it off from the tray's
  About window)

--------------------------------------------------------------------
WHAT'S NEW IN v3.4
--------------------------------------------------------------------
AuraTxt is now open source under the MIT License (see LICENSE).

A reliability release -- fixes found in a full code review:
- Snippet tabs: "Insert Below" on the last entry can be saved
  again; an entry starting with --//-- no longer disappears after
  saving; if the tab's file was changed by another program while
  the window was open, AuraTxt no longer overwrites the wrong entry
  (it reloads and puts your edit on the clipboard)
- An empty AI response now shows "(No result received)" instead of
  staying on "Processing...", and Replace is only available once
  real text has arrived
- Replace / history paste won't paste something another app copied
  in the split second before the paste, and two actions fired at
  almost the same time each paste back into their own window
- A profile with an empty strip-pattern tag can no longer hang a
  request
- auracfg: "provider --set" no longer removes models that actions
  still use; duplicate model names are refused; settings accept
  on/off and reject invalid values without saving anything;
  "profile --new" with an unknown --base fails instead of creating
  a catch-all profile; command-line changes now keep a
  config.json.bak, so "auracfg restore" works
- If Replace or a history paste can't go through (the target app
  wouldn't take focus, or the clipboard changed), the text is put
  back on the clipboard and a tray notice asks you to press Ctrl+V
  -- the result is never lost silently
- Snippet tab files drop blank lines at the start and end each time
  they're saved (e.g. the 20 empty slots old files still carry);
  blank lines between entries are kept
- New: in a snippet tab, Ctrl+drag an entry up or down to reorder
  it (Esc or releasing outside the list cancels)

--------------------------------------------------------------------
QUICK START
--------------------------------------------------------------------
1. Extract this zip to any folder, e.g. C:\Tools\ -- it unpacks
   into an "AuraTXT" subfolder
2. Run AuraTXT\AuraTxt.exe -- a small icon appears in the system tray
3. Highlight some text in any application and try the action bar
4. To configure providers, models, and actions: right-click the
   tray icon -> Settings (opens auracfg.exe)

No API key is required to start -- Google Translate, Youdao
Dictionary, WordReference, and Oxford Learner's Dictionary all work
out of the box.

--------------------------------------------------------------------
UPGRADING -- PLEASE READ
--------------------------------------------------------------------
This package includes a ready-to-use config.json, prompts/,
profiles/, and themes/ so it works immediately after unzipping.

If you already have AuraTxt installed and have customized your own
actions, prompts, or API keys: do NOT extract this zip on top of
your existing folder. Doing so will overwrite those files with the
defaults included here and your customizations will be lost.

Safe ways to upgrade:
  a) Extract this zip to a NEW folder, then copy your old
     config.json, prompts\, profiles\, themes\, and snippets\ over
     from your previous install, OR
  b) Back up config.json, prompts\, profiles\, themes\, and
     snippets\ from your old folder before overwriting it, then
     restore them afterwards.

Tip: auracfg automatically keeps a config.json.bak on every save
from its Settings tool. If something goes wrong there, run
"auracfg restore" to recover the last config.json.bak. This does
NOT protect against a zip overwrite -- always back up manually
before upgrading.

--------------------------------------------------------------------
CREATING A CUSTOM ACTION
--------------------------------------------------------------------
Actions are what show up in the action bar. To add your own:

1. Right-click the tray icon -> Settings (or run auracfg.exe
   directly)
2. From the main menu, go to Action Features -> Add Action
3. Follow the prompts:
   - Action ID (no spaces, e.g. "summarize")
   - Icon name from lucide.dev (e.g. "list")
   - Model to use (pick from your configured providers, or a
     built-in one)
   - Whether it's interactive (adds a second pane for typing your
     own instruction alongside the AI output)
   - Prompt file (use {SelectedText} for the highlighted text and,
     for interactive actions, {UserInput} for what you type)
   - Hotkey (optional)
   - Enabled and display order
4. Save from the main menu -- the new action appears in the action
   bar immediately, no restart needed

--------------------------------------------------------------------
MORE HELP
--------------------------------------------------------------------
Project home:  https://github.com/ldd-palm/AuraTxt
Releases:      https://github.com/ldd-palm/AuraTxt/releases
License:       MIT -- see the LICENSE file in this folder

Full documentation (README.md) is available on the project home
page above.
