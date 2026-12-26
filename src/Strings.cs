using System.Globalization;

namespace Obrez;

/// Все надписи программы: русский и английский рядом.
/// Язык берётся из Windows. Для проверки его можно задать переменной OBREZ_LANG (ru или en).
public static class S
{
    static readonly bool Ru = (Environment.GetEnvironmentVariable("OBREZ_LANG") ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "ru";
    static string T(string ru, string en) => Ru ? ru : en;

    // Окно
    public static readonly string Open = T("Открыть", "Open");
    public static readonly string Save = T("Сохранить видео", "Save video");
    public static readonly string Undo = T("Отменить", "Undo");
    public static readonly string Cancel = T("Отмена", "Cancel");
    public static readonly string DropHint = T("Перетащи сюда видео", "Drop a video here");
    public static readonly string DropHintMore = T("или нажми, чтобы выбрать файл", "or click to choose a file");
    public static readonly string PlayHint = T("Смотреть или остановить: пробел. По кадру: ← →", "Play or pause: Space. Step by frame: ← →");
    public static readonly string Result = T("Останется", "Result");

    // Инструменты
    public static readonly string TabTrim = T("Обрезка", "Trim");
    public static readonly string TabCrop = T("Кадр", "Crop");
    public static readonly string TabDraw = T("Рисунок", "Draw");
    public static readonly string TabSound = T("Звук", "Sound");
    public static readonly string TabLook = T("Фильтры", "Filters");
    public static readonly string TipTrim = T("Обрезка: 1", "Trim: 1");
    public static readonly string TipCrop = T("Кадр: 2", "Crop: 2");
    public static readonly string TipDraw = T("Рисунок: 3", "Draw: 3");
    public static readonly string TipSound = T("Звук: 4", "Sound: 4");
    public static readonly string TipLook = T("Фильтры: 5", "Filters: 5");

    // Обрезка
    public static readonly string StartHere = T("Начало здесь", "Start here");
    public static readonly string EndHere = T("Конец здесь", "End here");
    public static readonly string TrimHint = T("Проведи по ленте, чтобы выбрать кусок", "Drag along the strip to select a part");
    public static readonly string Cut = T("Вырезать", "Cut");
    public static readonly string CutRestore = T("Вернуть", "Restore");

    // Кадр
    public static readonly string Free = T("Свободно", "Free");
    public static readonly string CropReset = T("Весь кадр", "Full frame");

    // Рисунок
    public static readonly string Thin = T("Тонко", "Thin");
    public static readonly string Medium = T("Средне", "Medium");
    public static readonly string Thick = T("Толсто", "Thick");
    public static readonly string DrawHint = T("Рисуй прямо на видео. Щелчок по линии выбирает её", "Draw right on the video. Click a line to select it");
    public static readonly string ShowFrom = T("Появится здесь", "Show from here");
    public static readonly string ShowTo = T("Исчезнет здесь", "Hide from here");
    public static readonly string ShowAlways = T("На всё видео", "Whole video");
    public static readonly string Delete = T("Удалить", "Delete");

    // Звук
    public static readonly string OriginalSound = T("Звук видео", "Video sound");
    public static readonly string NoSound = T("В видео нет звука", "The video has no sound");
    public static readonly string AddMusic = T("Наложить звук", "Add sound");
    public static readonly string RemoveMusic = T("Убрать", "Remove");
    public static readonly string MusicHint = T("Начнётся вместе с готовым видео", "Starts with the finished video");
    public static readonly string BadMusic = T("В этом файле нет звука.", "This file has no sound.");
    public static readonly string MusicSilent = T("Этот звук не слышен при просмотре, но в сохранённом видео он будет", "You can't hear this sound in the preview, but it will be in the saved video");

    // Фильтры
    public static readonly string Brightness = T("Яркость", "Brightness");
    public static readonly string Contrast = T("Контраст", "Contrast");
    public static readonly string Saturation = T("Насыщенность", "Saturation");
    public static readonly string Gray = T("Чёрно-белое", "Black and white");
    public static readonly string Reset = T("Сбросить", "Reset");
    public static readonly string LookHint = T("Фильтры видны на паузе и в сохранённом видео", "Filters show when paused and in the saved video");

    // Вопросы
    public static readonly string AskSave = T("Сохранить правки?", "Save your edits?");
    public static readonly string AskSaveText = T("Готовое видео ещё не сохранено. Без сохранения правки пропадут.", "The finished video isn't saved yet. Without saving, your edits will be lost.");
    public static readonly string AskYes = T("Сохранить видео", "Save video");
    public static readonly string AskNo = T("Не сохранять", "Don't save");
    public static readonly string AskStop = T("Видео ещё сохраняется", "The video is still being saved");
    public static readonly string AskStopText = T("Если закрыть программу сейчас, файл не получится.", "If you close the app now, there will be no file.");
    public static readonly string AskWait = T("Подождать", "Wait");
    public static readonly string AskAbort = T("Прервать и закрыть", "Stop and close");

    // Ход работы
    public static readonly string Opening = T("Открываю", "Opening");
    public static readonly string Preparing = T("Готовлю лёгкую копию для просмотра", "Making a light copy for preview");
    public static readonly string Exporting = T("Сохраняю", "Saving");
    public static readonly string Saved = T("Видео сохранено: ", "Video saved: ");
    public static readonly string Cancelled = T("Сохранение отменено", "Saving cancelled");
    public static readonly string ShowInFolder = T("Показать в папке", "Show in folder");

    // Ошибки
    public static readonly string NoFfmpeg = T("Не найден ffmpeg. Положи ffmpeg.exe и ffprobe.exe рядом с программой.", "ffmpeg not found. Put ffmpeg.exe and ffprobe.exe next to the app.");
    public static readonly string CannotOpen = T("Не получилось открыть этот файл.", "Couldn't open this file.");
    public static readonly string NoVideo = T("В этом файле нет видео.", "This file has no video.");
    public static readonly string CannotSave = T("Не получилось сохранить видео.", "Couldn't save the video.");
    public static readonly string SameFile = T("Выбери другое имя: исходный файл программа не перезаписывает.", "Choose another name: the app never overwrites the original file.");
    public static readonly string NothingLeft = T("Вырезано всё видео, сохранять нечего.", "The whole video is cut, so there is nothing to save.");

    // Окна выбора файла
    static readonly string AllFiles = T("Все файлы", "All files") + "|*.*";
    public static readonly string VideoFilter = T("Видео", "Video") + "|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.wmv;*.m4v;*.ts;*.mts;*.flv;*.3gp;*.mpg;*.mpeg|" + AllFiles;
    public static readonly string SoundFilter = T("Звук", "Sound") + "|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.wma;*.mp4;*.mov;*.mkv;*.webm|" + AllFiles;
    public static readonly string SaveFilter = T("Видео MP4", "MP4 video") + "|*.mp4";
    public static readonly string Suffix = T(" (правка)", " (edited)");
}
