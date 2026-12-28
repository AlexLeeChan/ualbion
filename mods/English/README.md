# Corrections of the English edition

The English texts of Albion have misprints, sentences that were left out, and hints that lead the wrong way. This mod corrects about 1,270 of some 20,000,
after the German original. It is switched on; take `English` out of the setting `User.Gameplay.ActiveMods` to read the texts as they were published.

The texts themselves are not here. The files only say which words change:

```json
"150": ["ce635c4e", ["shell", "bowl"]]
```

That is: in text number 150, if its check sum is `ce635c4e` (the first 8 digits of SHA-256), put the second words in the place of the first ones. A number behind them says how
often the same words stand in the text before that place. A text with another check sum, e.g. of another edition, stays as it is, and a line in the log says so.
Single words of the conversations and one name are there as a whole.

`src/Tools/Translation` writes these files from a list of corrections. The corrections were made with much help of an AI (Claude Code). The words belong to the texts of
the game and are not under the MIT licence of the program.
