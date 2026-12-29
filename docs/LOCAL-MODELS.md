# Local models

A local model runs on your own computer. Chilli can start an agent that uses one, so you do not need an account with a model company.

## Built-in models

Chilli can run the model itself. You need no other program, only an agent (Claude Code or OpenCode).

1. Choose **+ > Local model… > Models…**.
2. Search for a model, paste a link from Hugging Face, or choose **Add a file…** for a `.gguf` file you have. An added file stays where it is. Models you already have in `~/models` or from LM Studio, Hugging Face, llama.cpp, Jan and GPT4All are in the list already. **Remove…** takes such a model off the list and never deletes it.
3. Look at the label: **fits**, **tight** or **too big** for this computer. One version is marked as suggested.
4. Press **Start…**, then choose a folder and an agent.

The first time, Chilli downloads its engine, a fixed release of [llama.cpp](https://github.com/ggml-org/llama.cpp), and checks it.

**Switch the model:** click its name in the status bar. The session and its conversation stay. The new model has to load and read the conversation again, so its first answer takes longer. One model is loaded at a time, so all sessions with a built-in model change together. A model that holds less text than the running sessions need is refused.

**Memory:** after 10 minutes without work the model leaves the memory and comes back with the next message.

**Limits:** only GGUF models in one file. No Codex yet, and no Macs with Intel chips. Windows needs the Visual C++ runtime of Microsoft, which most computers have.

## Chat without an agent

Choose **+ > Chat with a local model**, or **Chat** beside a model in **Models…**. The chat sends only your messages to the model, not the long instructions of an agent, so it answers sooner. It has no access to files and runs no commands.

The gear opens the settings:

| Setting | What it does |
| --- | --- |
| Thinking | On, short, off, or as the model likes. Off is faster. Some models do not think at all. |
| Context size | How much text the model holds at a time, with the memory it needs. A change loads the model again. While sessions use the model, a change waits until they are closed. |
| Longest answer | Ends an answer at this length. |
| Creativity | The temperature: 0 is exact, above 1 is playful. |
| Instructions | Text the model reads before every chat. |
| More | Top P, Top K, Min P, repeat penalty. Empty means the model's own value. |

### Files

The paper clip, or dropping files on the page, takes PDF, Word, Excel, PowerPoint, OpenDocument, EPUB, RTF, CSV, code and other text. Chilli reads them on your computer; nothing is uploaded and nothing in a file is run.

- A sheet is read as rows like in a CSV file. Pictures, charts and formulas are left out; the value of a formula is read.
- Of a long file the model gets the start, and is told that the rest is missing. All files of a message share 200,000 characters.
- A PDF that is only pictures of pages has no text. Use a copy with text recognition (OCR).
- Files with a password, and Word, Excel and PowerPoint files from before 2007, are not read. On Windows this is also true for a PDF that only forbids printing or copying.

### Context and Compact

The line below the message field shows how much of the context the chat uses. **Compact** lets the model write a short summary of the older messages and read that instead. You still see every message.

### Web search

The globe beside the message switches it on for one chat. It is off in new chats, unless you choose **Start new chats with web search on** where you set up the search.

| Search | Key | Where your question goes |
| --- | --- | --- |
| Free search | None, about 100 searches a day | You.com first. If there is no answer, also Exa, then Wikipedia. |
| Tavily, Brave Search | Your own | That service |
| SearXNG | None | The server whose address you enter |

Your question is sent, or the words the model writes for the search from your question and the last messages. Files are never part of it. Chilli then opens up to 3 of the pages found and gives their best parts to the model; the search service does not learn which. The words and the pages stand below the answer. A model can still get things wrong, so open the page when it matters.

Chats are files in Chilli's data folder on this computer, in `chats`. Other programs you run could read them.

## Start a session with another model program

1. Install a model program: [Ollama](https://ollama.com/download) or [LM Studio](https://lmstudio.ai/download). llama.cpp works too.
2. Get a model that can **use tools**. Ollama has [a list](https://ollama.com/search?c=tools).
3. Install an agent: OpenCode, Codex or Claude Code. The start page shows how.
4. In Chilli choose **+ > Local model…**, then a folder, a model and an agent, and press **Start**.

Chilli installs no other model program and downloads nothing without your click.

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

- Chilli talks only to model programs on this computer (`127.0.0.1`). It asks huggingface.co only when you search for or download a model.
- The built-in engine answers only requests with its key. Every session with a built-in model knows this key and could load or unload the model with it.
- The settings are for that one session. Your own agent settings and logins are not changed, and a saved login is not sent to the model program.
- A session that was started with a local model stays local. If the model program does not answer after a restart, Chilli starts nothing and tells you.
- Chilli never starts a local model together with the option that skips permission questions.
- The agent itself may still open web pages and check for updates. It can run any program you allow it to run, also one that uses a cloud model.
- Through Chilli's window commands it cannot start other sessions or type into a session that may use a cloud model.
- LM Studio can pass work to another computer of yours (LM Link). Turn that off in LM Studio if you do not want it.
- If you leave the agent and type `codex` or `claude` in the same session again, check the model it shows before you go on. Typed by hand, `codex` uses its own settings, and in an OpenCode session `claude` is the normal Claude.
