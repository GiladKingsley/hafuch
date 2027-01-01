<div align="center">

# הפוך · Hafuch

![פעמיים Shift והטקסט מתהפך](docs/flip.gif)

**יצא הפוך? קחו הפוך.**

[English below](#english)

</div>

<div dir="rtl">

כתבתם `tnt tbh cvrhui` במקום "אמא אני בהריון"? לוחצים פעמיים על Shift, הטקסט מתהפך לשפה הנכונה, והמקלדת עוברת אליה כדי שתמשיכו לכתוב.

- **רק מה שהפוך מתהפך.** ב־"עשיתי deploy ועכשיו קהקרטאיןמע ןד גם׳מ" רק הסוף ישתנה.
- **לא יצא מה שרציתם?** עוד פעמיים Shift מציע תיקון אחר, ובסוף חוזר למקור.
- **אפשר גם לסמן טקסט** ולהפוך רק אותו.
- **אפשר גם בלי ללחוץ.** מפעילים **Fix as I Type** בתפריט, והפוך מתקן מילים תוך כדי הקלדה, כשהוא בטוח. התיקון לא במקום? פעמיים Shift או ⌘Z (ב־Windows, ‏Ctrl+Z) מבטלים אותו. זה כבוי עד שמפעילים, ולא פועל בטרמינל ובעורכי קוד.
- יושב בשורת התפריטים, וב־Windows ליד השעון. תחת **Settings** אפשר להחליף את הקיצור ל־⌘ או ל־⌥ הימני, או למקשים שתבחרו, כמו ‎⌃⌥H‎ (ב־Windows, ל־Ctrl הימני, לפעמיים Ctrl או לכל צירוף מקשים שתבחרו), ולבחור באילו אפליקציות הוא לא יתקן לבד.

### התקנה ב־Mac

דרוש macOS 14 ומעלה, ומקלדות אנגלית ועברית מופעלות.

**הורדה**

1. מורידים את קובץ ה־zip מעמוד [Releases](../../releases/latest), פותחים וגוררים את Hafuch לתיקיית היישומים.
2. פותחים. macOS יחסום את האפליקציה, כי היא לא חתומה אצל Apple (זה עולה 99 דולר בשנה).
3. הולכים אל **הגדרות המערכת ← פרטיות ואבטחה**, גוללים אל **אבטחה** ולוחצים **פתיחה בכל זאת**.
4. בחלון של Hafuch לוחצים **Allow…**, ומפעילים את Hafuch ברשימת **נגישות** שנפתחת.

**או בנייה מהקוד**, בלי האזהרה של macOS. צריך את Command Line Tools של Xcode 16 ומעלה:

</div>

```bash
git clone https://github.com/GiladKingsley/hafuch.git && cd hafuch && ./build.sh --install
```

<div dir="rtl">

**הפסיק לעבוד אחרי עדכון או בנייה מחדש?** מסירים את Hafuch מרשימת הנגישות, מוסיפים מחדש ומפעילים שוב את האפליקציה.

### התקנה ב־Windows

דרוש Windows 10 או 11, עם מקלדות אנגלית ועברית.

**הורדה**

1. מורידים את `Hafuch-Setup.exe` מעמוד [Releases](../../releases/latest) ופותחים.
2. ייתכן ש־Windows יציג אזהרה, כי הקובץ לא חתום. לוחצים על **More info** ואז על **Run anyway**.
3. ממשיכים בהתקנה. היא לא דורשת הרשאות מנהל, וגם מעדכנת גרסה קודמת.

כדי שהפוך ייפתח עם המחשב, מדליקים את **Start with Windows** ב־**Settings**.

**או בנייה מהקוד.** צריך את [‎.NET SDK](https://dotnet.microsoft.com/download) 8 ומעלה:

</div>

```powershell
git clone https://github.com/GiladKingsley/hafuch.git
cd hafuch
dotnet build Windows/App -c Release
```

<div dir="rtl">

מתקבל קובץ אחד, `build\windows\Hafuch\bin\Release\net48\Hafuch.exe`. אפשר פשוט לפתוח אותו. כדי להכין ממנו קובץ התקנה, עם תפריט התחל והסרה רגילה, פותחים את `Windows\Setup\Hafuch.iss` ב־[Inno Setup](https://jrsoftware.org/isinfo.php) 6, בוחרים **Build › Compile** ופותחים את `build\windows\Hafuch-Setup.exe` שנוצר.

- **מקשים דביקים (Sticky Keys).** Windows מציע להפעיל אותם אחרי חמש לחיצות רצופות על Shift, וזה קורה בקלות עם הקיצור של הפוך. לכן כל עוד הפוך פועל עם הקיצור הזה, הוא מכבה את ההצעה, ומחזיר אותה כשסוגרים אותו. מי שמשתמש במקשים דביקים יכול להמשיך כרגיל: אם הם דלוקים כשפותחים את הפוך בפעם הראשונה, הקיצור שלו יהיה F8, ואפשר לבחור אחר ב־**Settings**.
- **בתוכנות שפועלות כמנהל** הוא לא עובד, כי Windows לא מרשה לתוכנה רגילה להקליד בהן.

### פרטיות

אפליקציה שרואה מה מקלידים צריכה להסביר את עצמה:

- אין בה שום קוד שמתחבר לרשת.
- ההקלדה האחרונה (עד 600 תווים) נשמרת בזיכרון בלבד, ונמחקת בלחיצת עכבר, ב־Return‏ (Enter) או במעבר לאפליקציה אחרת.
- לדיסק נשמרות רק ההגדרות שלכם: הקיצור, אם לתקן תוך כדי הקלדה, ובאילו אפליקציות לא.
- מילה שביטלתם את התיקון שלה נשמרת בזיכרון כדי שלא תתוקן שוב, עד שהופכים אותה ידנית או סוגרים את האפליקציה.
- בזמן שהטקסט מתהפך היא מעכבת לרגע את המקשים שלכם, כדי שלא ייכנסו באמצע, ואז מעבירה אותם הלאה.
- ב־Mac היא מתעלמת משדות סיסמה שמוגנים על ידי macOS. ב־Windows היא מתעלמת משדות שמזדהים כשדות סיסמה, כמו אלה שבדפדפנים. סיסמה שמקלידים בטרמינל לא מזדהה ככה.
- באפליקציות שלא חושפות את הטקסט המסומן, ובטקסטים ארוכים, היא משתמשת לרגע בלוח ההעתקה ומחזירה אותו לקדמותו. אם היסטוריית הלוח של Windows פועלת, טקסט מסומן שהועתק ככה עשוי להופיע בה.

כל הקוד שרץ באפליקציה נמצא בתיקיות [App](App) ו־[Core](Core), בערך 1,600 שורות. הקוד של Windows נמצא ב־[Windows/App](Windows/App) וב־[Windows/Core](Windows/Core), בערך 3,200 שורות.

### למה צריך מודל?

כדי להפוך אותיות לא צריך מודל: לכל מקש יש אות אחת בכל שפה. הקושי הוא לדעת **אילו מילים** להפוך.

- **להפוך הכול** עובד רק כשהכול שגוי. אם התחלתם נכון ושכחתם להחליף שפה, זה הורס את החצי התקין.
- **רשימת מילים** לא מכירה שמות, סלנג ושגיאות הקלדה. ויש מקשים שיוצרים מילה אמיתית בשתי השפות: `do` הוא "גם", `to` הוא "אם", ו־`go` הוא "עם".
- **המודל** בודק כמה סביר כל צירוף אותיות בכל שפה, ואילו מילים באות יחד. "do you" נפוץ, "גם you" לא. כך הוא בוחר את הקריאה הסבירה ביותר של כל השורה.

אלה ארבעת המצבים שבדקנו. החלק שיצא הפוך מודגש:

| המצב | מה קרה | מה הקלדתם | מה התכוונתם |
|---|---|---|---|
| **הכול הפוך** | לא שמתם לב לשפה בכלל | <code><b>tnt tbh cvrhui</b></code> | אמא אני בהריון |
| **שכחתם להחליף** | התחלתם נכון, עברתם לשפה אחרת ולא החלפתם מקלדת | <code dir="ltr">see you at 8, <b>,chtu hhi</b></code> | <span dir="ltr">see you at 8, תביאו יין</span> |
| **שמתם לב באמצע** | התחלתם הפוך, החלפתם מקלדת והמשכתם | <code><b>akuo nv</b> קורה אחי</code> | שלום מה קורה אחי |
| **פספסתם החלפה אחת** | החלפתם נכון הלוך ושוב, ושכחתם בפעם האחרונה | <code>עשיתי deploy ועכשיו <b>קהקרטאיןמע ןד גם׳מ</b></code> | עשיתי deploy ועכשיו everything is down |

וזה אחוז השורות שיצאו נכונות לגמרי בלחיצה אחת, ובעמודה האחרונה בלי ללחוץ בכלל:

| המצב | להפוך הכול | רשימת מילים | הפוך | הפוך, תוך כדי הקלדה |
|---|---|---|---|---|
| הכול הפוך | 100 | 61 | **99.9** | 89 |
| שכחתם להחליף | 0 | 55 | **98.3** | 83 |
| שמתם לב באמצע | 0 | 56 | **99.1** | 87 |
| פספסתם החלפה אחת | 0 | 46 | **95.7** | 77 |

תוך כדי הקלדה הוא זהיר יותר, כי אף אחד לא ביקש ממנו לתקן. בבדיקה על 476,000 מילים שהוקלדו נכון הוא לא שינה אף אחת.

זה לא צ'אטבוט. זו טבלה של חצי מגה־בייט שסופרת אותיות ומילים, רצה על המחשב שלכם ועונה בפחות מאלפית שנייה.

</div>

---

## English

Typed Hebrew on the English layout, or the other way round? Double-tap Shift. Hafuch flips the text to the right language and switches the keyboard, so you can keep typing. The name means both "flipped" and a kind of coffee.

- **Only the wrong words flip.** Words that were right stay as they are.
- **Not what you wanted?** Double-tap again for another reading, and finally the original.
- **Select text** to flip just that.
- **Or press nothing at all.** Turn on **Fix as I Type** in the menu, and Hafuch flips words while you type, when it is sure. Not what you wanted? Double-tap Shift or ⌘Z (Ctrl+Z on Windows) takes it back. It is off until you turn it on, and stays out of terminals and code editors.
- Lives in the menu bar, or next to the clock on Windows. Under **Settings** you can change the shortcut to the right ⌘ or right ⌥ key, or keys you pick, like ⌃⌥H (on Windows: right Ctrl, double-tap Ctrl, or any keys you pick), and choose the apps where it should not fix anything by itself.

### Install on a Mac

Needs macOS 14 or later, with an English and a Hebrew keyboard enabled.

**Download**

1. Get the zip from [Releases](../../releases/latest), open it and drag Hafuch to Applications.
2. Open it. macOS will block it, because it is not signed with Apple (that costs $99 a year).
3. Go to **System Settings › Privacy & Security**, scroll to **Security** and click **Open Anyway**.
4. In the Hafuch window, click **Allow…** and turn Hafuch on in the **Accessibility** list that opens.

**Or build it yourself**, with no warning from macOS. This needs the Xcode 16 Command Line Tools or later:

```bash
git clone https://github.com/GiladKingsley/hafuch.git && cd hafuch && ./build.sh --install
```

**Stopped working after an update or a rebuild?** Remove Hafuch from the Accessibility list, add it again and restart it.

### Install on Windows

Needs Windows 10 or 11, with an English and a Hebrew keyboard.

**Download**

1. Get `Hafuch-Setup.exe` from [Releases](../../releases/latest) and open it.
2. Windows may warn you about it, because it is not signed. Click **More info**, then **Run anyway**.
3. Go on with the installation. It needs no administrator rights, and it also updates an earlier version.

To have Hafuch open with your PC, turn on **Start with Windows** in **Settings**.

**Or build it yourself.** This needs the [.NET SDK](https://dotnet.microsoft.com/download) 8 or later:

```powershell
git clone https://github.com/GiladKingsley/hafuch.git
cd hafuch
dotnet build Windows/App -c Release
```

You get a single file, `build\windows\Hafuch\bin\Release\net48\Hafuch.exe`. You can simply open it. To make an installer from it, with a Start menu entry and an uninstaller, open `Windows\Setup\Hafuch.iss` in [Inno Setup](https://jrsoftware.org/isinfo.php) 6, choose **Build › Compile**, and open the `build\windows\Hafuch-Setup.exe` you get.

- **Sticky Keys.** Windows offers to turn it on when you press Shift five times in a row, which is easily done with Hafuch's shortcut. So while Hafuch runs with that shortcut it switches the offer off, and brings it back when it quits. If you use Sticky Keys, nothing changes for you: when it is on the first time you open Hafuch, the shortcut is F8 instead, and you can pick another in **Settings**.
- **In programs run as administrator** it does not work, because Windows does not let an ordinary program type into them.

### Privacy

An app that sees your typing owes you an explanation:

- It contains no networking code.
- Your recent typing (up to 600 characters) is kept in memory only, and forgotten when you click, press Return (Enter) or switch apps.
- The only thing saved to disk is your settings: the shortcut, whether to fix as you type, and the apps where not to.
- A word whose fix you took back is kept in memory so it is not fixed again, until you flip it yourself or quit.
- While text is being flipped it holds your keys back for a moment, so they do not land in the middle, and then passes them on.
- On a Mac it ignores password fields protected by macOS. On Windows it ignores boxes that say they are for a password, like those in browsers. A password typed in a terminal does not say so.
- In apps that do not expose the selected text, and for long texts, it borrows the clipboard for a moment and puts it back. If you keep a clipboard history on Windows, selected text that had to be copied this way may show up in it.

All the code that runs in the app is in [App](App) and [Core](Core), about 1,600 lines. The code for Windows is in [Windows/App](Windows/App) and [Windows/Core](Windows/Core), about 3,200 lines.

### Why does this need a model?

Flipping letters does not: every key has one letter in each language, and Hafuch remembers which keys you pressed, so nothing gets lost. The hard part is knowing **which words** to flip.

- **Flipping everything** only works when everything is wrong. If you started right and forgot to switch, it ruins the good half.
- **A word list** does not know names, slang or typos. And some keys spell a real word in both languages: `do` is גם, `to` is אם, `go` is עם.
- **The model** scores how likely each run of letters is in each language, and which words go together: "do you" is common, "גם you" is not. Then it picks the most likely reading of the whole line.

These are the four situations we measured. The part that came out wrong is in bold:

| Situation | What happened | What you typed | What you meant |
|---|---|---|---|
| **All of it is wrong** | You never noticed the layout | <code><b>tnt tbh cvrhui</b></code> | <span dir="rtl">אמא אני בהריון</span> |
| **Forgot to switch** | You started right, moved to the other language, and did not change the keyboard | <code>see you at 8, <b>,chtu hhi</b></code> | see you at 8, תביאו יין |
| **Noticed midway** | You started wrong, changed the keyboard and carried on | <code dir="rtl"><b>akuo nv</b> קורה אחי</code> | <span dir="rtl">שלום מה קורה אחי</span> |
| **Missed one switch** | You switched back and forth correctly, then forgot the last time | <code dir="rtl">עשיתי deploy ועכשיו <b>קהקרטאיןמע ןד גם׳מ</b></code> | <span dir="rtl">עשיתי deploy ועכשיו everything is down</span> |

And this is how many lines come out exactly right on the first press, in percent. In the last column nobody presses anything:

| Situation | Flip everything | Word list | Each word alone | Hafuch | Hafuch, as you type |
|---|---|---|---|---|---|
| All of it is wrong | 100 | 60.9 | 96.2 | **99.9** | 89.1 |
| Forgot to switch | 0 | 55.4 | 93.8 | **98.3** | 83.3 |
| Noticed midway | 0 | 55.8 | 94.0 | **99.1** | 86.9 |
| Missed one switch | 0 | 45.6 | 90.5 | **95.7** | 77.2 |

"Word list" flips whatever is not among the 30,000 commonest words of its language. "Each word alone" is the same model without looking at the rest of the line.

As you type it is more careful, because nobody asked it to change anything. Given 476,000 words that were typed correctly, it changed none of them. Messier text, full of names and abbreviations, can still trip it up on rare occasions.

These are 40,000 simulated accidents for each situation, made from everyday [Tatoeba](https://tatoeba.org) sentences (CC BY 2.0) the model was not trained on. Run it yourself with `python3 Tools/benchmark.py`.

It is not a chatbot or a large language model. It is half a megabyte of letter and word counts that runs on your computer and answers in under a millisecond.

### Rebuilding the model

It was counted from about 570 million words of open web text: [FineWeb](https://huggingface.co/datasets/HuggingFaceFW/fineweb) for English and [FineWeb-2](https://huggingface.co/datasets/HuggingFaceFW/fineweb-2) for Hebrew, by Hugging Face, under [ODC-By 1.0](https://opendatacommons.org/licenses/by/1-0/). The text is not in this repo; the first command downloads it.

```bash
pip install numpy pyarrow huggingface_hub
python3 Tools/collect_corpus.py corpus 600
python3 Tools/train.py corpus Resources/model.bin
```

`./test.sh` runs the checks. `./release.sh` tests, builds and packs a release. On Windows, `dotnet run --project Windows/Tests -c Release` runs the checks.

## License

[MIT](LICENSE). The fonts in `promo/fonts` have their own [Open Font License](promo/fonts).
