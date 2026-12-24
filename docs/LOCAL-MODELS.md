# Local models

A local model runs on your own computer. Chilli can start an agent that uses one, so you do not need an account with a model company.

## Start a session

1. Install a model program: [Ollama](https://ollama.com/download) or [LM Studio](https://lmstudio.ai/download). llama.cpp works too.
2. Get a model that can **use tools**. Ollama has [a list](https://ollama.com/search?c=tools).
3. Install an agent: OpenCode, Codex or Claude Code. The start page shows how.
4. In Chilli choose **+ > Local model…**, then a folder, a model and an agent, and press **Start**.

Chilli installs and downloads nothing by itself.

## Which agent

| Agent | Works with | Good to know |
| --- | --- | --- |
| OpenCode | Ollama, LM Studio, llama.cpp | Needs version 2. Asks before it changes files or runs commands. |
| Codex | Ollama and LM Studio, on their usual ports | |
| Claude Code | Ollama, LM Studio, llama.cpp | Works with many local models, but Anthropic does not support this. |

## When something does not work

| Chilli says | What to do |
| --- | --- |
| No model program is running | Open Ollama or LM Studio. In LM Studio also turn on the local server. Then choose **Check again**. |
| Context too small | The context is how much text the model holds at a time. An agent needs at least 25k tokens, better 64k. Ollama: Settings, context length. LM Studio: load the model again with a larger context length. llama.cpp: `--ctx-size 64000`. |
| Cannot use tools | Choose another model. An agent works with tools. |
| The name has characters Chilli does not pass on | Start llama-server with `--alias my-model`. |
| The model is not listed | Is its program on another port? Open **My model program uses another port**. |

The first answer can take a minute or more. A model that needs most of your memory is slow.

## Privacy and safety

- Chilli talks only to model programs on this computer (`127.0.0.1`).
- The settings are for that one session. Your own agent settings and logins are not changed, and a saved login is not sent to the model program.
- A session that was started with a local model stays local. If the model program does not answer after a restart, Chilli starts nothing and tells you.
- Chilli never starts a local model together with the option that skips permission questions.
- The agent itself may still open web pages and check for updates. It can run any program you allow it to run, also one that uses a cloud model.
- Through Chilli's window commands it cannot start other sessions or type into a session that may use a cloud model.
- LM Studio can pass work to another computer of yours (LM Link). Turn that off in LM Studio if you do not want it.
- If you leave the agent and type `codex` or `claude` in the same session again, check the model it shows before you go on. Typed by hand, `codex` uses its own settings, and in an OpenCode session `claude` is the normal Claude.
