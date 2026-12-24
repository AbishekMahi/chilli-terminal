# Engineering rules

What good code looks like in this project, and why. [CLAUDE.md](../CLAUDE.md) is the short version. How the parts fit together is in [ARCHITECTURE.md](ARCHITECTURE.md).

## Design

- One file has one job, and its first lines say which. Split a file when it has two reasons to change, not when it reaches a number of lines.
- Keep rules apart from the system. A rule ("may this phone answer?") is a plain function that takes values and returns a value. The code that reads a file or draws a row calls it. That is what makes it testable.
- Do not build for a need nobody has yet: no option without a user, no base class with one child, no wrapper that only passes a call on.
- State has one owner. The session host owns sessions and their output. The window owns settings and tabs. The page only shows and asks.
- Messages between page and program are JSON with a type `t`. A request that needs an answer carries `rid`. The program checks every field; the page is not trusted to be right.

## Style

- Formatters decide the layout: Prettier 3 for `web/` and `tests/`, CSharpier for C#. Do not argue with them and do not format by hand.
- Names are whole English words that say what a thing is: `sessionId`, not `sid2`; `isAllowed`, not `flag`. One letter is fine for a loop index or a short arrow function.
- Return early. More than three levels of nesting is a sign that a function is missing.
- No magic numbers: give them a name, with the unit in it (`RETRY_MS`, `MAX_BYTES`).
- An empty `catch` needs a comment that says why the error does not matter. Everything else is handled, shown to the user or logged.

### Comments

- Write why, not what. If a comment repeats the code, delete it. If the code needs an explanation of what it does, make the code clearer first.
- Say facts a reader can check: limits of an API, an order that matters, an attack that this line stops.
- No history ("changed in 1.3"), no names of people, no ticket or batch codes, no jokes, no capitals for emphasis. Git knows the history.

## C#

- Nothing blocks the window thread: no file, process, network or pipe work on it. Use `Task.Run` and post the answer back.
- Everything with `Dispose` is in a `using`, or has one clear owner that disposes it. Native handles are closed on every path.
- Give every wait a time limit, and every read a size limit.
- Compare names and keys with `StringComparison.Ordinal`; paths with `Os.Names`. Write numbers and dates for files with the invariant culture.
- Shared code asks `Os` for differences between Windows and macOS. `#if MAC` only where an API does not exist on the other system.
- Platform calls live in one place each, with the documentation name of the function.

## JavaScript

- Strict mode, `const` first, no globals except the few named in the first lines of a file. A script that is loaded on demand puts one object on `window`.
- Build elements with `textContent`. `innerHTML` only takes fixed markup of our own (icons) or text from a sanitizer or highlighter that escapes it.
- Read the layout first, then write to it. Never in turns inside a loop.
- Remove listeners, observers, timers and terminals when their owner closes. Everything kept per session goes when the session goes.
- Draw only what changed. Long lists show only the rows in view, or use `content-visibility`.

## Speed and memory

Chilli stays open all day beside heavy programs, so its idle cost matters most.

- Start-up shows the window first. Everything else loads on first use through a `*-boot.js` file.
- A hidden or minimised window does nothing on a timer. Prefer an event over polling; if you must poll, once a second at most, and only while something needs it.
- Output of a terminal is the hot path: no JSON per byte, no string building per character, no layout reads. Batch per frame.
- Every buffer, list, map and cache has a limit and an owner who clears it.
- Measure before and after when you change something for speed, with the same steps, and write the numbers into the pull request. No numbers, no claim.

## Security

[SAFETY-RULES.md](SAFETY-RULES.md) has the full list. The ones that matter in every change:

- All text from outside is hostile: file names, git output, terminal titles, web pages, other programs on this computer.
- Start programs with a list of arguments, never with a joined command line. Find them with `ProgPath`, not by bare name.
- Check a path with `SafePath` before use. No network paths, no links that lead out of the folder.
- Fail closed: if a check cannot run, the answer is no.
- Permission comes from a real click of the user in the window. A program, an agent or a phone cannot give it.
- Never write secrets to a log, a command line or a file without protection.

## Interface

- [UI-RULES.md](UI-RULES.md) has colours, sizes and words. Use the CSS variables and the shared classes; do not add a second look for the same thing.
- Every state is designed: loading, empty, error, too long, too many, no permission.
- Everything works with the keyboard and has a name for screen readers. Colour is never the only sign.

## Tests

- A fix starts with a test that fails. A rule gets a unit test for the normal case, the edge and the attack.
- Tests do not touch the user's settings, sessions or folders, and do not open windows over the user's work. They use a profile of their own (`CHILLI_PROFILE`) and the temp folder.
- Tests that check the text of the source read it through `tests/source.js`, which ignores formatting.
- No sleeping for luck: wait for the thing you need, with a limit.

## Git and releases

- One commit, one reason. The first line says what is different now, in plain words.
- Versions follow [semantic versioning](https://semver.org). The version is in the four project files, `web/help-data.js` and `CHANGELOG.md`; `tests/test-help.js` checks that they agree.
- A release is built by `.github/workflows/release.yml` from a tag, never on somebody's computer.
