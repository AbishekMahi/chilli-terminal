Real Claude Code permission dialogs captured in use (palette: "Save the current prompt as a test sample"; files
appear in %LOCALAPPDATA%\Chilli\prompt-samples). Copy them here. tests/test-uiagent-dialog.js loads every *.txt:
  name.tool.txt   must be recognised as a tool dialog (yes option found)
  name.other.txt  must not be a tool dialog (trust, login, MCP server, ...)
  name.txt        must parse without an error (kind is printed)
The sample is the dialog region as `prompt` shows it (secrets masked). Never put real secrets here.
