<div align="center">

# הפוך · Hafuch

![פעמיים Shift והטקסט מתהפך](docs/flip.gif)

**יצא הפוך? קחו הפוך.**

[English below](#english)

</div>

<div dir="rtl">

כתבתם `tnt tbh csrl` במקום "אמא אני בדרך"? לוחצים פעמיים על Shift, הטקסט מתהפך לשפה הנכונה, והמקלדת עוברת אליה כדי שתמשיכו לכתוב.

- **רק מה שהפוך מתהפך.** ב־"עשיתי deploy ועכשיו קהקרטאיןמע ןד גם׳מ" רק הסוף ישתנה.
- **לא יצא מה שרציתם?** עוד פעמיים Shift מציע תיקון אחר, ובסוף חוזר למקור.
- **אפשר גם לסמן טקסט** ולהפוך רק אותו.
- יושב בשורת התפריטים. שם גם אפשר להחליף את הקיצור ל־⌘ או ל־⌥ הימני.

### התקנה

דרוש macOS 14 ומעלה, ומקלדות אנגלית ועברית מופעלות.

**הורדה**

1. מורידים את `Hafuch-1.0.zip` מעמוד [Releases](../../releases/latest), פותחים וגוררים את Hafuch לתיקיית היישומים.
2. פותחים. macOS יחסום את האפליקציה, כי היא לא חתומה אצל Apple (זה עולה 99 דולר בשנה).
3. הולכים אל **הגדרות המערכת ← פרטיות ואבטחה**, גוללים אל **אבטחה** ולוחצים **פתיחה בכל זאת**.
4. מאשרים ל־Hafuch גישה תחת **פרטיות ואבטחה ← נגישות**.

**או בנייה מהקוד**, בלי האזהרה של macOS. צריך את Command Line Tools של Xcode 16 ומעלה:

</div>

```bash
git clone https://github.com/GiladKingsley/hafuch.git && cd hafuch && ./build.sh --install
```

<div dir="rtl">

**הפסיק לעבוד אחרי עדכון או בנייה מחדש?** מסירים את Hafuch מרשימת הנגישות, מוסיפים מחדש ומפעילים שוב את האפליקציה.

### פרטיות

אפליקציה שרואה מה מקלידים צריכה להסביר את עצמה:

- אין בה שום קוד שמתחבר לרשת.
- ההקלדה האחרונה (עד 600 תווים) נשמרת בזיכרון בלבד, ונמחקת בלחיצת עכבר, ב־Return או במעבר לאפליקציה אחרת.
- לדיסק נשמר רק הקיצור שבחרתם.
- היא מתעלמת משדות סיסמה שמוגנים על ידי macOS.
- באפליקציות שלא חושפות את הטקסט המסומן, ובטקסטים ארוכים, היא משתמשת לרגע בלוח ההעתקה ומחזירה אותו לקדמותו.

כל הקוד שרץ באפליקציה נמצא בתיקיות [App](App) ו־[Core](Core), פחות מ־900 שורות.

</div>

---

## English

Typed Hebrew on the English layout, or the other way round? Double-tap Shift. Hafuch flips the text to the right language and switches the keyboard, so you can keep typing. The name means both "flipped" and a kind of coffee.

- **Only the wrong words flip.** Words that were right stay as they are.
- **Not what you wanted?** Double-tap again for another reading, and finally the original.
- **Select text** to flip just that.
- Lives in the menu bar, where you can change the shortcut to the right ⌘ or right ⌥ key.

### Install

Needs macOS 14 or later, with an English and a Hebrew keyboard enabled.

**Download**

1. Get `Hafuch-1.0.zip` from [Releases](../../releases/latest), open it and drag Hafuch to Applications.
2. Open it. macOS will block it, because it is not signed with Apple (that costs $99 a year).
3. Go to **System Settings › Privacy & Security**, scroll to **Security** and click **Open Anyway**.
4. Allow Hafuch under **Privacy & Security › Accessibility**.

**Or build it yourself**, with no warning from macOS. This needs the Xcode 16 Command Line Tools or later:

```bash
git clone https://github.com/GiladKingsley/hafuch.git && cd hafuch && ./build.sh --install
```

**Stopped working after an update or a rebuild?** Remove Hafuch from the Accessibility list, add it again and restart it.

### Privacy

An app that sees your typing owes you an explanation:

- It contains no networking code.
- Your recent typing (up to 600 characters) is kept in memory only, and forgotten when you click, press Return or switch apps.
- The only thing saved to disk is your choice of shortcut.
- It ignores password fields protected by macOS.
- In apps that do not expose the selected text, and for long texts, it borrows the clipboard for a moment and puts it back.

All the code that runs in the app is in [App](App) and [Core](Core), under 900 lines.

### How it works

Hafuch remembers which physical keys you pressed, so a flip loses nothing. A half-megabyte model scores each word as typed and as flipped, then picks the most likely reading of the whole line. It knows letter patterns, common words, and which words go together: `do` and `גם` are the same keys, but only one of them comes before "you".

On everyday sentences it was not trained on, the first press gets the whole line right 99.9% of the time when all of it was typed on the wrong layout, and 98.2% when you started right and forgot to switch.

The model was counted from about 570 million words of open web text: [FineWeb](https://huggingface.co/datasets/HuggingFaceFW/fineweb) and [FineWeb-2](https://huggingface.co/datasets/HuggingFaceFW/fineweb-2) by Hugging Face, under [ODC-By 1.0](https://opendatacommons.org/licenses/by/1-0/). `Tools/collect_corpus.py` and `Tools/train.py` rebuild it. The sentences used for testing come from [Tatoeba](https://tatoeba.org) (CC BY 2.0).

`./test.sh` runs the checks. `./release.sh` tests, builds and packs a release.

## License

[MIT](LICENSE). The fonts in `promo/fonts` have their own [Open Font License](promo/fonts).
