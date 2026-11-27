# סטודיו HTML ל־Windows

[הורדות לגרסה 1.0](https://github.com/Zvi-Dorsz-Zion/OfflineHtmlStudio/releases/tag/windows-v1.0.0)

התוכנה מיועדת ל־Windows 10 או 11 במהדורת x64 עם ‎.NET Framework 4.7.2 ומעלה.

| חבילה | הפעלה |
| --- | --- |
| Portable | מחלצים את כל ה־ZIP לתיקייה מקומית שיש אליה הרשאת כתיבה, למשל בכונן USB, ומפעילים את `OfflineHtmlStudio.exe`. מנוע WebView2 כלול בתיקיית `Runtime`. נתוני דפים ורשימת פרויקטים נשמרים בתיקיית `Data` לצד התוכנה. |
| OfflineSetup | מחלצים את כל ה־ZIP ומפעילים `Setup.exe`. החבילה כוללת מתקין WebView2 אופלייני ומתקין לתוכנה. |
| MSI | למחשב עם WebView2 גרסה 130 ומעלה. פותחים את קובץ ה־MSI. ההתקנה מוסיפה קיצור דרך לתפריט התחל ואפשרות „פתח באמצעות” ל־HTML, HTM ו־ZIP. אפשר להסיר דרך הגדרות האפליקציות. |

כדי להעביר את הגרסה הניידת עם הנתונים, סוגרים אותה ומעתיקים את כל התיקייה. לפרויקט נייד כדאי לשמור גם את קובצי המקור באותו כונן. חלצו את מנוע התצוגה לכונן מקומי או USB. ב־Windows 10 עם NTFS, ההפעלה הראשונה מעניקה לרכיבי התצוגה הרשאות קריאה והרצה בתיקיית המנוע. [הוראות Microsoft למנוע הנייד](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution#the-fixed-version-runtime-distribution-mode)

## שימוש

- גוררים קובץ, תיקייה או ZIP למסך הספרייה או לסרגל העליון. אפשר גם לפתוח דרך הכפתורים.
- כשפותחים תיקייה, דף בשם `index.html` או `index.htm` בתיקייה הראשית מקבל עדיפות. בלחיצה על „דפים” אפשר לבחור דף אחר.
- עריכה בעורך חיצוני ושמירה מרעננות את התצוגה של פרויקט פתוח. ZIP נפתח מעותק מחולץ למשך הצפייה.
- דרך „אבחון” אפשר לראות הודעות JavaScript, שגיאות ובקשות למשאבים חסרים או חיצוניים. פרויקט שמסתמך על שירות רשת זקוק לחלופה מקומית.
- `Ctrl+O` פותח קובץ, `F5` מרענן ו־`F11` מחליף מצב מסך מלא.

## בנייה ובדיקה

נדרשים Windows x64, ‏Python ‏64 סיביות בגרסה 3.9 עד 3.12 עם Pillow, מהדר ‎.NET Framework וחבילת NuGet ‏`Microsoft.Web.WebView2` בגרסה `1.0.2792.45`. מריצים `python windows/build_windows.py` משורש המאגר. אפשר למסור את הנתיב לחבילה באמצעות `--sdk`. התוצרים נוצרים בתוך `windows/build`.

לאריזת שתי ההפצות המלאות מורידים מ־Microsoft את מתקין Evergreen Standalone ל־x64 אל `windows/build/package/MicrosoftEdgeWebView2RuntimeInstallerX64.exe`, ומחלצים את מנוע Fixed Version ל־x64 לתוך `windows/build/fixed`. מריצים את סקריפט הבנייה עם `--package`. הסקריפט מאמת את חתימות Microsoft לפני האריזה. [הורדת המנועים](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)

לבדיקת הרצה מעתיקים את תיקיית התוכנה מתוצרי הבנייה או מחלצים את ה־ZIP הנייד לתיקיית בדיקה ומריצים `windows/tests/run.ps1 -AppDir <path>` ב־PowerShell. הבדיקה משתמשת בפרופיל זמני ובודקת מודולים, קריאת JSON, רענון אחרי שמירה, חסימת בקשת רשת, ZIP ושמירת נתונים נפרדת לכל פרויקט.