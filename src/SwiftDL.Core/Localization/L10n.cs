namespace SwiftDL.Core.Localization;

/// <summary>
/// 多语言：中文 / 英文 / 俄文 / 法文 / 德文 / 阿拉伯文 / 西班牙文 / 葡萄牙文。
/// 界面文本统一走 <see cref="T"/>，切换语言后调用各窗口的 ApplyLanguage() 重新赋值。
/// </summary>
public static class L10n
{
    public const string Zh = "zh-CN";
    public const string En = "en";
    public const string Ru = "ru";
    public const string Fr = "fr";
    public const string De = "de";
    public const string Ar = "ar";
    public const string Es = "es";
    public const string Pt = "pt";

    private static readonly string[] Order = [Zh, En, Ru, Fr, De, Ar, Es, Pt];

    public static readonly (string Id, string Name)[] Languages =
    [
        (Zh, "简体中文"),
        (En, "English"),
        (Ru, "Русский"),
        (Fr, "Français"),
        (De, "Deutsch"),
        (Ar, "العربية"),
        (Es, "Español"),
        (Pt, "Português")
    ];

    private static string _current = Zh;

    public static string Current => _current;

    public static bool IsRtl => _current == Ar;

    public static string Normalize(string? id) =>
        Languages.FirstOrDefault(language => string.Equals(language.Id, id, StringComparison.OrdinalIgnoreCase)).Id ?? Zh;

    public static void Set(string? id) => _current = Normalize(id);

    private static readonly Dictionary<string, string[]> Table = Build();

    /// <summary>按当前语言取文本；找不到 key 时回退到中文。</summary>
    public static string T(string key, params object?[] args)
    {
        if (!Table.TryGetValue(key, out var row))
        {
            return key;
        }

        var index = Array.IndexOf(Order, _current);
        var text = row[index >= 0 ? index : 0];
        return args.Length == 0 ? text : string.Format(text, args);
    }

    private static Dictionary<string, string[]> Build()
    {
        var table = new Dictionary<string, string[]>(StringComparer.Ordinal);

        void Add(string key, string zh, string en, string ru, string fr, string de, string ar, string es, string pt) =>
            table[key] = [zh, en, ru, fr, de, ar, es, pt];

        // 通用
        Add("tray_open", "打开主窗口", "Open main window", "Открыть окно", "Ouvrir la fenêtre", "Hauptfenster öffnen", "فتح النافذة الرئيسية", "Abrir ventana principal", "Abrir janela principal");
        Add("tray_exit", "退出", "Exit", "Выход", "Quitter", "Beenden", "خروج", "Salir", "Sair");
        Add("app_title", "SwiftDL 下载器", "SwiftDL Downloader", "SwiftDL — загрузчик", "SwiftDL Téléchargeur", "SwiftDL Downloader", "SwiftDL مُنزِّل", "SwiftDL Descargador", "SwiftDL Baixador");
        Add("app_subtitle", "多线程下载器", "Multi-threaded downloader", "Многопоточный загрузчик", "Téléchargeur multithread", "Multithread-Downloader", "مُنزِّل متعدد الخيوط", "Descargador multiproceso", "Baixador multithread");
        Add("settings", "设置", "Settings", "Настройки", "Paramètres", "Einstellungen", "الإعدادات", "Ajustes", "Configurações");
        Add("save", "保存", "Save", "Сохранить", "Enregistrer", "Speichern", "حفظ", "Guardar", "Salvar");
        Add("cancel", "取消", "Cancel", "Отмена", "Annuler", "Abbrechen", "إلغاء", "Cancelar", "Cancelar");
        Add("close", "关闭", "Close", "Закрыть", "Fermer", "Schließen", "إغلاق", "Cerrar", "Fechar");
        Add("browse", "浏览…", "Browse…", "Обзор…", "Parcourir…", "Durchsuchen…", "استعراض…", "Examinar…", "Procurar…");
        Add("pause", "暂停", "Pause", "Пауза", "Pause", "Pause", "إيقاف مؤقت", "Pausar", "Pausar");
        Add("resume", "继续", "Resume", "Продолжить", "Reprendre", "Fortsetzen", "استئناف", "Reanudar", "Retomar");
        Add("open", "打开", "Open", "Открыть", "Ouvrir", "Öffnen", "فتح", "Abrir", "Abrir");
        Add("open_folder", "打开目录", "Open folder", "Открыть папку", "Ouvrir le dossier", "Ordner öffnen", "فتح المجلد", "Abrir carpeta", "Abrir pasta");
        Add("save_to", "保存到", "Saving to", "Сохраняется в", "Enregistré dans", "Speichern unter", "الحفظ في", "Guardando en", "Salvando em");
        Add("copy_path", "复制保存路径", "Copy path", "Копировать путь", "Copier le chemin", "Pfad kopieren", "نسخ المسار", "Copiar ruta", "Copiar caminho");
        Add("format_note", "该服务器不支持断点续传，暂停后继续将从头重新下载。仍要暂停吗？",
            "This server does not support resuming; continuing will restart from zero. Pause anyway?",
            "Сервер не поддерживает докачку; продолжение начнётся с нуля. Всё равно приостановить?",
            "Ce serveur ne prend pas en charge la reprise ; continuer relancera depuis zéro. Mettre en pause ?",
            "Dieser Server unterstützt keine Fortsetzung; Fortsetzen lädt von vorn. Trotzdem pausieren?",
            "لا يدعم هذا الخادم الاستئناف؛ سيبدأ الاستمرار من الصفر. إيقاف مؤقت على أي حال؟",
            "Este servidor no admite reanudación; continuar reiniciará desde cero. ¿Pausar igualmente?",
            "Este servidor não suporta retomada; continuar recomeçará do zero. Pausar mesmo assim?");

        // 主窗口
        Add("search_placeholder", "搜索文件名或链接…", "Search file name or link…", "Поиск по имени или ссылке…", "Rechercher un nom ou un lien…", "Dateiname oder Link suchen…", "ابحث عن اسم الملف أو الرابط…", "Buscar nombre o enlace…", "Pesquisar nome ou link…");
        Add("total_speed", "实时总速度", "Total speed", "Общая скорость", "Vitesse totale", "Gesamtgeschwindigkeit", "السرعة الإجمالية", "Velocidad total", "Velocidade total");
        Add("category", "分类", "Categories", "Категории", "Catégories", "Kategorien", "الفئات", "Categorías", "Categorias");
        Add("cat_all", "全部", "All", "Все", "Tous", "Alle", "الكل", "Todos", "Todos");
        Add("cat_active", "下载中", "Downloading", "Загружается", "En cours", "Wird geladen", "قيد التنزيل", "Descargando", "Baixando");
        Add("cat_pending", "排队与暂停", "Queued & paused", "В очереди и на паузе", "En attente et en pause", "Wartend & pausiert", "في الانتظار ومتوقف", "En cola y en pausa", "Na fila e pausados");
        Add("cat_done", "已完成", "Completed", "Завершено", "Terminés", "Abgeschlossen", "مكتمل", "Completados", "Concluídos");
        Add("cat_failed", "失败与取消", "Failed & canceled", "Ошибки и отменённые", "Échecs et annulés", "Fehler & abgebrochen", "فشل وملغى", "Fallidos y cancelados", "Falhas e cancelados");
        Add("cat_bytype", "按类型", "By type", "По типу", "Par type", "Nach Typ", "حسب النوع", "Por tipo", "Por tipo");
        Add("cat_video", "视频", "Video", "Видео", "Vidéo", "Video", "فيديو", "Vídeo", "Vídeo");
        Add("cat_audio", "音频", "Audio", "Аудио", "Audio", "Audio", "صوتيات", "Audio", "Áudio");
        Add("cat_archive", "压缩包", "Archives", "Архивы", "Archives", "Archive", "أرشيف", "Comprimidos", "Arquivos");
        Add("cat_doc", "文档", "Documents", "Документы", "Documents", "Dokumente", "مستندات", "Documentos", "Documentos");
        Add("cat_program", "程序安装包", "Installers", "Установщики", "Installateurs", "Installationsprogramme", "مثبّتات", "Instaladores", "Instaladores");
        Add("cat_torrent", "种子 / 磁力", "Torrents / magnets", "Торренты / магниты", "Torrents / magnets", "Torrents / Magnete", "تورنت / مغناطيس", "Torrents / magnets", "Torrents / magnets");
        Add("cat_other", "其他", "Others", "Другое", "Autres", "Sonstiges", "أخرى", "Otros", "Outros");
        Add("pair_code", "扩展配对码", "Extension pairing code", "Код сопряжения", "Code d'appairage", "Kopplungscode", "رمز اقران الإضافة", "Código de emparejamiento", "Código de emparelhamento");
        Add("copy_code", "复制配对码", "Copy code", "Копировать код", "Copier le code", "Code kopieren", "نسخ الرمز", "Copiar código", "Copiar código");
        Add("url_placeholder", "粘贴下载链接或 magnet，回车开始", "Paste a link or magnet, Enter to start", "Вставьте ссылку или magnet, Enter — начать", "Collez un lien ou un magnet, Entrée pour démarrer", "Link oder Magnet einfügen, Enter zum Starten", "ألصق رابطًا أو magnet ثم Enter للبدء", "Pega un enlace o magnet, Enter para iniciar", "Cole um link ou magnet, Enter para iniciar");
        Add("start_download", "开始下载", "Start download", "Начать загрузку", "Démarrer", "Herunterladen", "بدء التنزيل", "Iniciar descarga", "Iniciar download");
        Add("batch_links", "批量链接", "Batch links", "Пакет ссылок", "Liens en lot", "Link-Stapel", "روابط متعددة", "Enlaces en lote", "Links em lote");
        Add("col_file", "文件", "File", "Файл", "Fichier", "Datei", "الملف", "Archivo", "Arquivo");
        Add("col_progress", "进度", "Progress", "Прогресс", "Progression", "Fortschritt", "التقدم", "Progreso", "Progresso");
        Add("col_speed", "速度", "Speed", "Скорость", "Vitesse", "Geschwindigkeit", "السرعة", "Velocidad", "Velocidade");
        Add("col_remaining", "剩余", "Left", "Осталось", "Reste", "Rest", "المتبقي", "Restante", "Restante");
        Add("col_connections", "连接", "Conns", "Соед.", "Conn.", "Verb.", "اتصالات", "Conex.", "Conex.");
        Add("col_priority", "优先级", "Priority", "Приоритет", "Priorité", "Priorität", "الأولوية", "Prioridad", "Prioridade");
        Add("col_status", "状态", "Status", "Статус", "État", "Status", "الحالة", "Estado", "Estado");
        Add("col_actions", "操作", "Actions", "Действия", "Actions", "Aktionen", "إجراءات", "Acciones", "Ações");
        Add("empty_title", "还没有下载任务", "No downloads yet", "Задач пока нет", "Aucun téléchargement", "Noch keine Downloads", "لا توجد تنزيلات بعد", "Aún no hay descargas", "Nenhum download ainda");
        Add("empty_sub", "粘贴链接或从浏览器扩展推送", "Paste a link or send it from the browser extension", "Вставьте ссылку или отправьте из расширения", "Collez un lien ou envoyez-le depuis l'extension", "Link einfügen oder aus der Erweiterung senden", "ألصق رابطًا أو أرسله من إضافة المتصفح", "Pega un enlace o envíalo desde la extensión", "Cole um link ou envie pela extensão");
        Add("status_port", "端口 18765 · 仅本机访问", "Port 18765 · local only", "Порт 18765 · только локально", "Port 18765 · local uniquement", "Port 18765 · nur lokal", "المنفذ 18765 · محلي فقط", "Puerto 18765 · solo local", "Porta 18765 · apenas local");
        Add("status_none", "暂无任务", "No tasks", "Нет задач", "Aucune tâche", "Keine Aufgaben", "لا مهام", "Sin tareas", "Sem tarefas");
        Add("status_summary", "共 {0} 个任务 · {1} 个下载中 · 显示 {2} 个", "{0} tasks · {1} downloading · {2} shown", "Задач: {0} · загружается: {1} · показано: {2}", "{0} tâches · {1} en cours · {2} affichées", "{0} Aufgaben · {1} aktiv · {2} sichtbar", "{0} مهمة · {1} قيد التنزيل · {2} معروضة", "{0} tareas · {1} descargando · {2} visibles", "{0} tarefas · {1} baixando · {2} exibidas");

        // 右键菜单
        Add("menu_inspect", "连接明细…", "Connection details…", "Детали соединений…", "Détails des connexions…", "Verbindungsdetails…", "تفاصيل الاتصالات…", "Detalles de conexión…", "Detalhes das conexões…");
        Add("menu_connections", "本任务连接数", "Connections for this task", "Соединения задачи", "Connexions de cette tâche", "Verbindungen dieser Aufgabe", "اتصالات هذه المهمة", "Conexiones de esta tarea", "Conexões desta tarefa");
        Add("menu_follow", "跟随全局设置", "Use global setting", "Как в общих настройках", "Suivre le réglage global", "Globale Einstellung", "اتبع الإعداد العام", "Usar ajuste global", "Usar configuração global");
        Add("menu_conns", "{0} 条", "{0} conns", "{0} соед.", "{0} conn.", "{0} Verb.", "{0} اتصال", "{0} conex.", "{0} conex.");
        Add("menu_open_file", "打开文件", "Open file", "Открыть файл", "Ouvrir le fichier", "Datei öffnen", "فتح الملف", "Abrir archivo", "Abrir arquivo");
        Add("menu_open_folder", "打开所在文件夹", "Open containing folder", "Открыть папку с файлом", "Ouvrir le dossier", "Ordner öffnen", "فتح المجلد الحاوي", "Abrir carpeta contenedora", "Abrir pasta");
        Add("menu_copy_url", "复制下载链接", "Copy link", "Копировать ссылку", "Copier le lien", "Link kopieren", "نسخ الرابط", "Copiar enlace", "Copiar link");
        Add("menu_restart", "重新下载", "Restart", "Скачать заново", "Recommencer", "Neu laden", "إعادة التنزيل", "Reiniciar", "Reiniciar");
        Add("menu_priority_high", "优先下载", "High priority", "Высокий приоритет", "Priorité haute", "Hohe Priorität", "أولوية عالية", "Prioridad alta", "Prioridade alta");
        Add("menu_priority_normal", "恢复普通优先级", "Normal priority", "Обычный приоритет", "Priorité normale", "Normale Priorität", "أولوية عادية", "Prioridad normal", "Prioridade normal");
        Add("menu_remove", "删除任务（保留文件）", "Remove task (keep file)", "Удалить задачу (файл остаётся)", "Supprimer la tâche (garder le fichier)", "Aufgabe entfernen (Datei behalten)", "حذف المهمة (مع حفظ الملف)", "Quitar tarea (conservar archivo)", "Remover tarefa (manter arquivo)");
        Add("menu_remove_file", "删除任务及文件", "Remove task and file", "Удалить задачу и файл", "Supprimer la tâche et le fichier", "Aufgabe und Datei löschen", "حذف المهمة والملف", "Quitar tarea y archivo", "Remover tarefa e arquivo");

        // 提示框
        Add("msg_cancel_title", "取消任务", "Cancel task", "Отмена задачи", "Annuler la tâche", "Aufgabe abbrechen", "إلغاء المهمة", "Cancelar tarea", "Cancelar tarefa");
        Add("msg_cancel_body", "取消后临时文件会被删除，确定取消“{0}”吗？", "The temporary file will be deleted. Cancel \"{0}\"?", "Временный файл будет удалён. Отменить «{0}»?", "Le fichier temporaire sera supprimé. Annuler « {0} » ?", "Die temporäre Datei wird gelöscht. „{0}“ abbrechen?", "سيُحذف الملف المؤقت. إلغاء \"{0}\"؟", "Se eliminará el archivo temporal. ¿Cancelar \"{0}\"?", "O arquivo temporário será excluído. Cancelar \"{0}\"?");
        Add("msg_conn_title", "连接数", "Connections", "Соединения", "Connexions", "Verbindungen", "الاتصالات", "Conexiones", "Conexões");
        Add("msg_conn_follow", "已改为跟随全局设置", "Now using the global setting", "Теперь как в общих настройках", "Suit désormais le réglage global", "Folgt nun der globalen Einstellung", "أصبح يتبع الإعداد العام", "Ahora usa el ajuste global", "Agora usa a configuração global");
        Add("msg_conn_n", "已改为 {0} 条连接", "Now {0} connections", "Теперь соединений: {0}", "{0} connexions désormais", "Jetzt {0} Verbindungen", "أصبح {0} اتصال", "Ahora {0} conexiones", "Agora {0} conexões");
        Add("msg_conn_note", "该设置只对之后重新开始下载的任务生效（暂停后继续即可按新连接数重开）。", "Applies when the download restarts (pause then resume).", "Применяется при повторном запуске загрузки.", "S'applique au redémarrage du téléchargement.", "Gilt beim Neustart des Downloads.", "يُطبَّق عند إعادة بدء التنزيل.", "Se aplica al reiniciar la descarga.", "Aplica-se ao reiniciar o download.");
        Add("msg_pause_title", "暂停下载", "Pause download", "Пауза загрузки", "Mettre en pause", "Download pausieren", "إيقاف التنزيل مؤقتًا", "Pausar descarga", "Pausar download");
        Add("msg_remove_title", "删除任务及文件", "Remove task and file", "Удалить задачу и файл", "Supprimer la tâche et le fichier", "Aufgabe und Datei löschen", "حذف المهمة والملف", "Quitar tarea y archivo", "Remover tarefa e arquivo");
        Add("msg_remove_body", "删除任务并删除{0}“{1}”？此操作不可恢复。", "Remove the task and delete the {0} \"{1}\"? This cannot be undone.", "Удалить задачу и {0} «{1}»? Действие необратимо.", "Supprimer la tâche et le {0} « {1} » ? Irréversible.", "Aufgabe und {0} „{1}“ löschen? Nicht umkehrbar.", "حذف المهمة و{0} \"{1}\"؟ لا يمكن التراجع.", "¿Quitar la tarea y el {0} \"{1}\"? No se puede deshacer.", "Remover a tarefa e o {0} \"{1}\"? Não pode ser desfeito.");
        Add("word_dir", "保存目录", "save folder", "папку сохранения", "dossier de sauvegarde", "Speicherordner", "مجلد الحفظ", "carpeta de guardado", "pasta de salvamento");
        Add("word_file", "已下载的文件", "downloaded file", "скачанный файл", "fichier téléchargé", "heruntergeladene Datei", "الملف الذي تم تنزيله", "archivo descargado", "arquivo baixado");
        Add("msg_create_failed", "无法创建任务", "Cannot create task", "Не удалось создать задачу", "Impossible de créer la tâche", "Aufgabe kann nicht erstellt werden", "تعذّر إنشاء المهمة", "No se pudo crear la tarea", "Não foi possível criar a tarefa");
        Add("msg_open_failed", "无法打开", "Cannot open", "Не удалось открыть", "Impossible d'ouvrir", "Öffnen nicht möglich", "تعذّر الفتح", "No se pudo abrir", "Não foi possível abrir");
        Add("msg_path_missing", "文件已经不在了，可能被移动、重命名或删除：\\n{0}", "The file is gone — it may have been moved, renamed or deleted:\\n{0}", "Файл отсутствует: возможно, он перемещён, переименован или удалён:\\n{0}", "Le fichier n'existe plus : déplacé, renommé ou supprimé :\\n{0}", "Die Datei ist nicht mehr vorhanden – verschoben, umbenannt oder gelöscht:\\n{0}", "الملف غير موجود: ربما نُقل أو أُعيدت تسميته أو حُذف:\\n{0}", "El archivo ya no existe: puede haberse movido, renombrado o eliminado:\\n{0}", "O arquivo não existe mais: pode ter sido movido, renomeado ou excluído:\\n{0}");

        // 批量链接窗口
        Add("lg_title", "批量添加链接", "Add links in batch", "Пакетное добавление ссылок", "Ajouter des liens en lot", "Links stapelweise hinzufügen", "إضافة روابط دفعة واحدة", "Añadir enlaces en lote", "Adicionar links em lote");
        Add("lg_hint", "每行一个 http / https / magnet 链接，重复的会自动去掉。", "One http / https / magnet link per line; duplicates are removed.", "По одной ссылке http / https / magnet в строке; повторы отбрасываются.", "Un lien http / https / magnet par ligne ; les doublons sont retirés.", "Ein http-/https-/magnet-Link pro Zeile; Duplikate werden entfernt.", "رابط http / https / magnet في كل سطر؛ تُحذف التكرارات.", "Un enlace http / https / magnet por línea; los duplicados se eliminan.", "Um link http / https / magnet por linha; duplicados são removidos.");
        Add("lg_autostart", "添加后立即开始下载", "Start downloading right away", "Начать загрузку сразу", "Démarrer immédiatement", "Sofort starten", "البدء فورًا بعد الإضافة", "Iniciar de inmediato", "Iniciar imediatamente");
        Add("lg_add", "添加", "Add", "Добавить", "Ajouter", "Hinzufügen", "إضافة", "Añadir", "Adicionar");
        Add("lg_tip", "小提示：磁力链会由内置 BT 引擎处理；添加大量任务时建议先把全局最大并发任务数调低，避免一起抢带宽。", "Tip: magnet links are handled by the built-in BT engine; lower the max concurrent tasks before adding many links.", "Совет: magnet-ссылки обрабатывает встроенный BT-движок; перед массовым добавлением уменьшите число одновременных задач.", "Astuce : les liens magnet sont gérés par le moteur BT intégré ; réduisez les tâches simultanées avant un ajout massif.", "Tipp: Magnet-Links verarbeitet die integrierte BT-Engine; vor dem Massenimport die parallelen Aufgaben reduzieren.", "تلميح: تُعالج روابط magnet بواسطة محرك BT المدمج؛ قلّل عدد المهام المتزامنة قبل الإضافة الجماعية.", "Consejo: los enlaces magnet los procesa el motor BT integrado; reduce las tareas simultáneas antes de añadir muchos.", "Dica: links magnet são tratados pelo motor BT integrado; reduza as tarefas simultâneas antes de adicionar muitos.");
        Add("lg_result", "已添加 {0} 个", "Added {0}", "Добавлено: {0}", "{0} ajoutés", "{0} hinzugefügt", "تمت إضافة {0}", "Añadidos {0}", "Adicionados {0}");
        Add("lg_dup", "重复 {0} 个", "duplicates {0}", "повторов: {0}", "doublons {0}", "Duplikate {0}", "مكرر {0}", "duplicados {0}", "duplicados {0}");
        Add("lg_invalid", "格式无效 {0} 个", "invalid {0}", "неверных: {0}", "invalides {0}", "ungültig {0}", "غير صالح {0}", "inválidos {0}", "inválidos {0}");
        Add("lg_failed", "失败 {0} 个（{1}）", "failed {0} ({1})", "ошибок: {0} ({1})", "échecs {0} ({1})", "Fehler {0} ({1})", "فشل {0} ({1})", "fallidos {0} ({1})", "falhas {0} ({1})");

        // 连接明细窗口
        Add("ins_title", "连接明细", "Connection details", "Детали соединений", "Détails des connexions", "Verbindungsdetails", "تفاصيل الاتصالات", "Detalles de conexión", "Detalhes das conexões");
        Add("ins_map", "分段位置图", "Segment map", "Карта сегментов", "Carte des segments", "Segmentkarte", "خريطة المقاطع", "Mapa de segmentos", "Mapa dos segmentos");
        Add("ins_done", "已完成", "Completed", "Завершено", "Terminés", "Abgeschlossen", "مكتمل", "Completados", "Concluídos");
        Add("ins_active", "下载中", "Downloading", "Загружается", "En cours", "Wird geladen", "قيد التنزيل", "Descargando", "Baixando");
        Add("ins_idle", "未开始", "Waiting", "Ожидание", "En attente", "Wartend", "بالانتظار", "En espera", "Aguardando");
        Add("ins_active_conn", "活跃连接", "Active connections", "Активные соединения", "Connexions actives", "Aktive Verbindungen", "اتصالات نشطة", "Conexiones activas", "Conexões ativas");
        Add("ins_speed", "当前速度", "Current speed", "Текущая скорость", "Vitesse actuelle", "Aktuelle Geschwindigkeit", "السرعة الحالية", "Velocidad actual", "Velocidade atual");
        Add("ins_progress", "总体进度", "Total progress", "Общий прогресс", "Progression totale", "Gesamtfortschritt", "التقدم الكلي", "Progreso total", "Progresso total");
        Add("ins_tip", "每 0.4 秒刷新一次", "Refreshing every 0.4 s", "Обновление каждые 0,4 с", "Rafraîchi toutes les 0,4 s", "Aktualisierung alle 0,4 s", "التحديث كل 0.4 ثانية", "Se actualiza cada 0,4 s", "Atualiza a cada 0,4 s");
        Add("ins_hint_missing", "任务不存在，可能已被删除。", "The task no longer exists.", "Задача не найдена.", "La tâche n'existe plus.", "Die Aufgabe existiert nicht mehr.", "المهمة غير موجودة.", "La tarea ya no existe.", "A tarefa não existe mais.");
        Add("ins_hint_idle", "该任务当前不在分段下载中。开始下载后才会有连接明细；单连接任务或服务器不支持 Range 时也只显示一条连接。", "This task is not downloading in segments right now. Details appear once it starts; a single-connection task or a server without Range support shows only one connection.", "Задача сейчас не загружается сегментами. Детали появятся после старта; при одном соединении или без поддержки Range будет одна строка.", "Cette tâche n'est pas en téléchargement segmenté. Les détails apparaissent au démarrage ; une seule connexion si le serveur ne gère pas Range.", "Diese Aufgabe lädt derzeit nicht segmentiert. Details erscheinen nach dem Start; ohne Range-Unterstützung gibt es nur eine Verbindung.", "هذه المهمة ليست قيد التنزيل المقطّع الآن. تظهر التفاصيل عند البدء؛ وعند عدم دعم Range يظهر اتصال واحد.", "Esta tarea no se está descargando por segmentos. Los detalles aparecen al iniciar; sin soporte Range solo hay una conexión.", "Esta tarefa não está a ser baixada em segmentos. Os detalhes aparecem ao iniciar; sem suporte a Range há apenas uma conexão.");

        // 设置窗口
        Add("set_title", "设置", "Settings", "Настройки", "Paramètres", "Einstellungen", "الإعدادات", "Ajustes", "Configurações");
        Add("set_savedir", "保存目录", "Save folder", "Папка сохранения", "Dossier de sauvegarde", "Speicherordner", "مجلد الحفظ", "Carpeta de guardado", "Pasta de salvamento");
        Add("set_concurrent", "同时下载任务数", "Concurrent downloads", "Одновременных задач", "Téléchargements simultanés", "Parallele Downloads", "التنزيلات المتزامنة", "Descargas simultáneas", "Downloads simultâneos");
        Add("set_connections", "单任务连接数", "Connections per task", "Соединений на задачу", "Connexions par tâche", "Verbindungen pro Aufgabe", "الاتصالات لكل مهمة", "Conexiones por tarea", "Conexões por tarefa");
        Add("set_downlimit", "下载限速（KB/s）", "Download limit (KB/s)", "Ограничение скачивания (КБ/с)", "Limite de téléchargement (Ko/s)", "Download-Limit (KB/s)", "حد التنزيل (كيلوبايت/ث)", "Límite de descarga (KB/s)", "Limite de download (KB/s)");
        Add("set_uplimit", "BT 上传限速（KB/s）", "BT upload limit (KB/s)", "Ограничение отдачи BT (КБ/с)", "Limite d'envoi BT (Ko/s)", "BT-Upload-Limit (KB/s)", "حد رفع BT (كيلوبايت/ث)", "Límite de subida BT (KB/s)", "Limite de upload BT (KB/s)");
        Add("set_limit_hint", "0 表示不限速；下载限速对 HTTP 与 BT 生效，上传限速仅对 BT 生效。", "0 means unlimited; the download limit applies to HTTP and BT, the upload limit only to BT.", "0 — без ограничения; лимит скачивания действует для HTTP и BT, отдачи — только для BT.", "0 = illimité ; la limite de téléchargement s'applique à HTTP et BT, celle d'envoi seulement à BT.", "0 = unbegrenzt; das Download-Limit gilt für HTTP und BT, das Upload-Limit nur für BT.", "0 يعني بلا حد؛ حد التنزيل يسري على HTTP وBT، وحد الرفع على BT فقط.", "0 = sin límite; el límite de descarga se aplica a HTTP y BT, el de subida solo a BT.", "0 = sem limite; o limite de download vale para HTTP e BT, o de upload apenas para BT.");
        Add("set_autoresume", "启动时自动恢复上次未完成的任务", "Resume unfinished tasks on startup", "Продолжать незавершённые задачи при запуске", "Reprendre les tâches inachevées au démarrage", "Unvollendete Aufgaben beim Start fortsetzen", "استئناف المهام غير المكتملة عند البدء", "Reanudar tareas inacabadas al iniciar", "Retomar tarefas inacabadas ao iniciar");
        Add("set_seed", "BT 任务完成后继续做种（本次运行有效）", "Keep seeding after BT tasks finish (this session)", "Раздавать после завершения BT (этот сеанс)", "Continuer le partage après un torrent (cette session)", "Nach BT-Abschluss weiter seeden (diese Sitzung)", "متابعة البذر بعد اكتمال BT (هذه الجلسة)", "Seguir sembrando tras completar BT (esta sesión)", "Continuar semeando após BT (esta sessão)");
        Add("set_tracker", "BT 公共 Tracker 加速（推荐开启，自动补充 peer 来源）", "Public BT trackers (recommended, adds more peers)", "Публичные BT-трекеры (рекомендуется, больше пиров)", "Trackers BT publics (recommandé, plus de pairs)", "Öffentliche BT-Tracker (empfohlen, mehr Peers)", "متتبعات BT العامة (موصى به، مزيد من الأقران)", "Trackers BT públicos (recomendado, más peers)", "Trackers BT públicos (recomendado, mais peers)");
        Add("set_proxy", "代理地址（留空跟随系统）", "Proxy (empty = system)", "Прокси (пусто = системный)", "Proxy (vide = système)", "Proxy (leer = System)", "الوكيل (فارغ = النظام)", "Proxy (vacío = sistema)", "Proxy (vazio = sistema)");
        Add("set_proxy_hint", "示例：http://127.0.0.1:7890 或 socks5://127.0.0.1:1080。只对 HTTP/HTTPS 下载生效，BT 不走代理。", "Example: http://127.0.0.1:7890 or socks5://127.0.0.1:1080. Applies to HTTP/HTTPS only; BT ignores the proxy.", "Пример: http://127.0.0.1:7890 или socks5://127.0.0.1:1080. Только для HTTP/HTTPS; BT прокси не использует.", "Exemple : http://127.0.0.1:7890 ou socks5://127.0.0.1:1080. HTTP/HTTPS uniquement ; BT ignore le proxy.", "Beispiel: http://127.0.0.1:7890 oder socks5://127.0.0.1:1080. Nur HTTP/HTTPS; BT nutzt keinen Proxy.", "مثال: http://127.0.0.1:7890 أو socks5://127.0.0.1:1080. لـ HTTP/HTTPS فقط؛ BT لا يستخدم الوكيل.", "Ejemplo: http://127.0.0.1:7890 o socks5://127.0.0.1:1080. Solo HTTP/HTTPS; BT no usa el proxy.", "Exemplo: http://127.0.0.1:7890 ou socks5://127.0.0.1:1080. Apenas HTTP/HTTPS; BT não usa o proxy.");
        Add("set_theme", "界面主题", "Theme", "Тема", "Thème", "Design", "المظهر", "Tema", "Tema");
        Add("set_language", "界面语言", "Language", "Язык", "Langue", "Sprache", "اللغة", "Idioma", "Idioma");
        Add("set_shutdown", "全部任务结束后自动关机", "Shut down when all tasks finish", "Выключить ПК после всех задач", "Éteindre après toutes les tâches", "Nach allen Aufgaben herunterfahren", "إيقاف التشغيل بعد انتهاء المهام", "Apagar al terminar todas las tareas", "Desligar ao terminar todas as tarefas");
        Add("set_note", "单任务连接数上限 128，也可以在任务上右键单独指定；这些设置对之后开始的任务生效。限速、代理与做种设置保存后立即生效；主题与语言切换立即生效；自动关机会先弹窗确认。",
            "Up to 128 connections per task; you can also set it per task via right-click. These apply to tasks started afterwards. Limits, proxy and seeding apply immediately; theme and language switch immediately; auto shutdown asks first.",
            "До 128 соединений на задачу; можно задать и в контекстном меню задачи. Действует для новых задач. Лимиты, прокси и раздача — сразу; тема и язык — сразу; выключение с подтверждением.",
            "Jusqu'à 128 connexions par tâche, réglable aussi par clic droit. Ces réglages s'appliquent aux tâches suivantes. Limites, proxy et partage immédiats ; thème et langue immédiats ; arrêt avec confirmation.",
            "Bis zu 128 Verbindungen pro Aufgabe, auch per Rechtsklick. Gilt für neue Aufgaben. Limits, Proxy und Seeding sofort; Design und Sprache sofort; Herunterfahren mit Nachfrage.",
            "حتى 128 اتصالًا لكل مهمة، ويمكن ضبطها من قائمة المهمة. تُطبَّق على المهام اللاحقة. الحدود والوكيل والبذر فورًا؛ المظهر واللغة فورًا؛ الإيقاف بطلب تأكيد.",
            "Hasta 128 conexiones por tarea, también por clic derecho. Se aplica a tareas nuevas. Límites, proxy y siembra inmediatos; tema e idioma inmediatos; apagar con confirmación.",
            "Até 128 conexões por tarefa, também por clique direito. Vale para tarefas novas. Limites, proxy e semeação imediatos; tema e idioma imediatos; desligar com confirmação.");
        Add("set_warn_dir", "请填写保存目录。", "Please enter a save folder.", "Укажите папку сохранения.", "Veuillez saisir un dossier.", "Bitte einen Speicherordner angeben.", "يرجى إدخال مجلد الحفظ.", "Introduce una carpeta de guardado.", "Informe uma pasta de salvamento.");
        Add("set_warn_concurrent", "同时下载任务数必须是正整数。", "Concurrent downloads must be a positive integer.", "Число одновременных задач должно быть положительным.", "Les téléchargements simultanés doivent être un entier positif.", "Parallele Downloads müssen eine positive Ganzzahl sein.", "يجب أن يكون عدد التنزيلات المتزامنة عددًا صحيحًا موجبًا.", "Las descargas simultáneas deben ser un entero positivo.", "Os downloads simultâneos devem ser um inteiro positivo.");
        Add("set_warn_connections", "单任务连接数必须是正整数。", "Connections per task must be a positive integer.", "Число соединений должно быть положительным.", "Les connexions par tâche doivent être un entier positif.", "Verbindungen pro Aufgabe müssen eine positive Ganzzahl sein.", "يجب أن يكون عدد الاتصالات عددًا صحيحًا موجبًا.", "Las conexiones por tarea deben ser un entero positivo.", "As conexões por tarefa devem ser um inteiro positivo.");
        Add("set_warn_down", "下载限速必须是不小于 0 的整数（0 表示不限速）。", "Download limit must be an integer ≥ 0 (0 = unlimited).", "Лимит скачивания — целое ≥ 0 (0 = без ограничения).", "La limite de téléchargement doit être un entier ≥ 0 (0 = illimité).", "Download-Limit muss eine Ganzzahl ≥ 0 sein (0 = unbegrenzt).", "حد التنزيل عدد صحيح ≥ 0 (0 = بلا حد).", "El límite de descarga debe ser un entero ≥ 0 (0 = sin límite).", "O limite de download deve ser um inteiro ≥ 0 (0 = sem limite).");
        Add("set_warn_up", "BT 上传限速必须是不小于 0 的整数（0 表示不限速）。", "BT upload limit must be an integer ≥ 0 (0 = unlimited).", "Лимит отдачи BT — целое ≥ 0 (0 = без ограничения).", "La limite d'envoi BT doit être un entier ≥ 0 (0 = illimité).", "BT-Upload-Limit muss eine Ganzzahl ≥ 0 sein (0 = unbegrenzt).", "حد رفع BT عدد صحيح ≥ 0 (0 = بلا حد).", "El límite de subida BT debe ser un entero ≥ 0 (0 = sin límite).", "O limite de upload BT deve ser um inteiro ≥ 0 (0 = sem limite).");
        Add("set_warn_bad_dir", "无法使用该目录：{0}", "Cannot use this folder: {0}", "Не удаётся использовать папку: {0}", "Dossier inutilisable : {0}", "Ordner nicht verwendbar: {0}", "تعذّر استخدام المجلد: {0}", "No se puede usar la carpeta: {0}", "Não é possível usar a pasta: {0}");

        // 确认下载窗口
        Add("cf_title", "确认下载", "Confirm download", "Подтвердить загрузку", "Confirmer le téléchargement", "Download bestätigen", "تأكيد التنزيل", "Confirmar descarga", "Confirmar download");
        Add("cf_question", "确定要下载以下内容吗？", "Download the following item?", "Скачать следующее?", "Télécharger l'élément suivant ?", "Folgendes herunterladen?", "هل تريد تنزيل ما يلي؟", "¿Descargar lo siguiente?", "Baixar o seguinte item?");
        Add("cf_remember", "以后都保存到此位置", "Always save here", "Всегда сохранять сюда", "Toujours enregistrer ici", "Immer hier speichern", "الحفظ هنا دائمًا", "Guardar siempre aquí", "Salvar sempre aqui");
        Add("cf_download", "下载", "Download", "Скачать", "Télécharger", "Herunterladen", "تنزيل", "Descargar", "Baixar");
        Add("cf_unknown_name", "未知文件名", "Unknown file name", "Неизвестное имя файла", "Nom de fichier inconnu", "Unbekannter Dateiname", "اسم ملف غير معروف", "Nombre de archivo desconocido", "Nome de arquivo desconhecido");
        Add("cf_title_torrent", "确认种子下载", "Confirm torrent download", "Подтвердить загрузку торрента", "Confirmer le torrent", "Torrent-Download bestätigen", "تأكيد تنزيل التورنت", "Confirmar descarga de torrent", "Confirmar download de torrent");
        Add("cf_title_magnet", "确认磁力下载", "Confirm magnet download", "Подтвердить загрузку magnet", "Confirmer le magnet", "Magnet-Download bestätigen", "تأكيد تنزيل المغناطيس", "Confirmar descarga de magnet", "Confirmar download de magnet");
        Add("cf_choose_dir", "选择保存目录", "Choose save folder", "Выберите папку", "Choisir un dossier", "Speicherordner wählen", "اختر مجلد الحفظ", "Elegir carpeta", "Escolher pasta");
        Add("cf_choose_file", "选择保存位置", "Choose save location", "Выберите место сохранения", "Choisir l'emplacement", "Speicherort wählen", "اختر موقع الحفظ", "Elegir ubicación", "Escolher local");
        Add("cf_empty_path", "保存位置不能为空。", "The save location cannot be empty.", "Путь сохранения не может быть пустым.", "L'emplacement ne peut pas être vide.", "Der Speicherort darf nicht leer sein.", "لا يمكن أن يكون موقع الحفظ فارغًا.", "La ubicación no puede estar vacía.", "O local não pode estar vazio.");
        Add("cf_bad_path", "保存位置不是有效的路径。", "The save location is not a valid path.", "Путь сохранения недействителен.", "L'emplacement n'est pas un chemin valide.", "Der Speicherort ist kein gültiger Pfad.", "موقع الحفظ ليس مسارًا صالحًا.", "La ubicación no es una ruta válida.", "O local não é um caminho válido.");
        Add("cf_all_files", "所有文件", "All files", "Все файлы", "Tous les fichiers", "Alle Dateien", "كل الملفات", "Todos los archivos", "Todos os arquivos");

        // 自动更新
        Add("upd_title", "发现新版本", "Update available", "Доступно обновление", "Mise à jour disponible", "Update verfügbar", "تحديث متاح", "Actualización disponible", "Atualização disponível");
        Add("upd_sub", "SwiftDL 有新版本可用，更新不会影响正在下载的任务。", "A newer SwiftDL is available. Running downloads are not affected.", "Доступна новая версия SwiftDL. Текущие загрузки не затрагиваются.", "Une version plus récente est disponible. Les téléchargements en cours ne sont pas affectés.", "Eine neuere Version ist verfügbar. Laufende Downloads bleiben unberührt.", "يتوفر إصدار أحدث. لن تتأثر التنزيلات الجارية.", "Hay una versión más reciente. Las descargas en curso no se ven afectadas.", "Há uma versão mais recente. Os downloads em andamento não são afetados.");
        Add("upd_current", "{0} → {1}", "{0} → {1}", "{0} → {1}", "{0} → {1}", "{0} → {1}", "{0} → {1}", "{0} → {1}", "{0} → {1}");
        Add("upd_notes", "更新说明", "Release notes", "Что нового", "Notes de version", "Versionshinweise", "ملاحظات الإصدار", "Notas de la versión", "Notas da versão");
        Add("upd_now", "立即更新", "Update now", "Обновить", "Mettre à jour", "Jetzt aktualisieren", "تحديث الآن", "Actualizar ahora", "Atualizar agora");
        Add("upd_later", "稍后提醒", "Remind me later", "Напомнить позже", "Me rappeler plus tard", "Später erinnern", "تذكيري لاحقًا", "Recordar más tarde", "Lembrar mais tarde");
        Add("upd_skip", "跳过此版本", "Skip this version", "Пропустить версию", "Ignorer cette version", "Version überspringen", "تخطي هذا الإصدار", "Omitir esta versión", "Ignorar esta versão");
        Add("upd_downloading", "正在下载更新… {0}", "Downloading update… {0}", "Загрузка обновления… {0}", "Téléchargement de la mise à jour… {0}", "Update wird geladen… {0}", "جارٍ تنزيل التحديث… {0}", "Descargando actualización… {0}", "Baixando atualização… {0}");
        Add("upd_ready", "下载完成，正在启动安装程序…", "Download complete, starting installer…", "Загрузка завершена, запуск установщика…", "Téléchargement terminé, lancement de l'installateur…", "Download fertig, Installer wird gestartet…", "اكتمل التنزيل، جارٍ تشغيل المثبّت…", "Descarga completa, iniciando el instalador…", "Download concluído, iniciando o instalador…");
        Add("upd_failed", "更新失败：{0}", "Update failed: {0}", "Ошибка обновления: {0}", "Échec de la mise à jour : {0}", "Update fehlgeschlagen: {0}", "فشل التحديث: {0}", "Error de actualización: {0}", "Falha na atualização: {0}");
        Add("upd_checking", "正在检查更新…", "Checking for updates…", "Проверка обновлений…", "Recherche de mises à jour…", "Suche nach Updates…", "جارٍ التحقق من التحديثات…", "Buscando actualizaciones…", "Verificando atualizações…");
        Add("upd_latest", "已是最新版本（{0}）", "You're up to date ({0})", "Установлена последняя версия ({0})", "Déjà à jour ({0})", "Aktuellste Version ({0})", "أنت على أحدث إصدار ({0})", "Ya está actualizado ({0})", "Já está atualizado ({0})");
        Add("set_update_enabled", "启动时检查 GitHub 新版本", "Check GitHub for updates on startup", "Проверять обновления на GitHub при запуске", "Vérifier les mises à jour au démarrage", "Beim Start nach Updates suchen", "التحقق من التحديثات عند البدء", "Buscar actualizaciones al iniciar", "Verificar atualizações ao iniciar");
        Add("set_check_now", "立即检查", "Check now", "Проверить", "Vérifier", "Jetzt prüfen", "تحقق الآن", "Comprobar ahora", "Verificar agora");
        Add("set_update_hint", "只读取 GitHub 公开 Release 信息，不上传任何本机数据；发现新版本后由你决定是否下载。", "Only reads public GitHub release data; nothing about this PC is uploaded. You decide whether to download.", "Читает только публичные данные GitHub; данные ПК не отправляются. Решение о загрузке — за вами.", "Lit uniquement les versions publiques GitHub ; aucune donnée locale n'est envoyée. Vous décidez du téléchargement.", "Liest nur öffentliche GitHub-Release-Daten; keine lokalen Daten werden gesendet. Sie entscheiden über den Download.", "يقرأ بيانات الإصدارات العامة فقط؛ لا تُرسَل بيانات الجهاز. القرار لك.", "Solo lee datos públicos de GitHub; no se envía información del equipo. Tú decides si descargar.", "Lê apenas dados públicos do GitHub; nada do PC é enviado. Você decide se baixar.");

        // 网页视频解析（yt-dlp）
        Add("vid_entry", "视频链接…", "Video link…", "Ссылка на видео…", "Lien vidéo…", "Videolink…", "رابط فيديو…", "Enlace de vídeo…", "Link de vídeo…");
        Add("vid_title", "解析网页视频", "Web video", "Видео со страницы", "Vidéo web", "Web-Video", "فيديو الويب", "Vídeo web", "Vídeo web");
        Add("vid_hint", "粘贴视频页面链接（YouTube、Bilibili 等），解析出清晰度后交给 SwiftDL 下载。首次使用会按需获取解析组件 yt-dlp。", "Paste a video page URL (YouTube, Bilibili, …), pick a quality, then download it with SwiftDL. yt-dlp is fetched on first use.", "Вставьте ссылку на страницу (YouTube, Bilibili…), выберите качество и скачайте через SwiftDL. При первом использовании загружается yt-dlp.", "Collez l'URL d'une page vidéo (YouTube, Bilibili…), choisissez une qualité, puis téléchargez avec SwiftDL. yt-dlp est téléchargé à la première utilisation.", "Füge eine Videoseite ein (YouTube, Bilibili…), wähle eine Qualität und lade sie mit SwiftDL. yt-dlp wird beim ersten Mal geladen.", "ألصق رابط صفحة فيديو (YouTube، Bilibili…)، اختر الجودة ثم نزّلها عبر SwiftDL. يُنزَّل yt-dlp عند أول استخدام.", "Pega la URL de una página de vídeo (YouTube, Bilibili…), elige la calidad y descárgala con SwiftDL. yt-dlp se descarga al primer uso.", "Cole a URL de uma página de vídeo (YouTube, Bilibili…), escolha a qualidade e baixe com o SwiftDL. O yt-dlp é baixado no primeiro uso.");
        Add("vid_analyze", "解析", "Analyze", "Разобрать", "Analyser", "Analysieren", "تحليل", "Analizar", "Analisar");
        Add("vid_analyzing", "正在解析…", "Analyzing…", "Разбор ссылки…", "Analyse en cours…", "Wird analysiert…", "جارٍ التحليل…", "Analizando…", "Analisando…");
        Add("vid_pick", "清晰度", "Quality", "Качество", "Qualité", "Qualität", "الجودة", "Calidad", "Qualidade");
        Add("vid_download", "下载选中", "Download selected", "Скачать выбранное", "Télécharger la sélection", "Auswahl herunterladen", "تنزيل المحدد", "Descargar selección", "Baixar selecionado");
        Add("vid_bad_url", "请输入有效的 http/https 链接。", "Enter a valid http/https URL.", "Введите корректную ссылку http/https.", "Saisissez une URL http/https valide.", "Bitte eine gültige http/https-URL eingeben.", "أدخل رابط http/https صالحًا.", "Introduce una URL http/https válida.", "Informe uma URL http/https válida.");
        Add("vid_no_format", "没有解析到可下载的格式（可能是直播、会员内容或 DRM 保护）。", "No downloadable formats found (live stream, members-only or DRM content?).", "Не найдено доступных форматов (прямой эфир, платный контент или DRM?).", "Aucun format téléchargeable (direct, contenu payant ou DRM ?).", "Keine downloadbaren Formate (Livestream, Mitglieder- oder DRM-Inhalt?).", "لا توجد صيغ قابلة للتنزيل (بث مباشر أو محتوى مدفوع أو DRM؟).", "No se encontraron formatos descargables (directo, contenido de pago o DRM?).", "Nenhum formato baixável (ao vivo, conteúdo pago ou DRM?).");
        Add("vid_tool_failed", "解析组件不可用：{0}", "Extractor unavailable: {0}", "Компонент недоступен: {0}", "Composant indisponible : {0}", "Extraktor nicht verfügbar: {0}", "المكوّن غير متاح: {0}", "Extractor no disponible: {0}", "Extrator indisponível: {0}");
        Add("vid_tool_install", "正在获取 yt-dlp（约 15MB）…", "Fetching yt-dlp (~15 MB)…", "Загрузка yt-dlp (~15 МБ)…", "Téléchargement de yt-dlp (~15 Mo)…", "yt-dlp wird geladen (~15 MB)…", "جارٍ تنزيل yt-dlp ‏(~15 ميغابايت)…", "Obteniendo yt-dlp (~15 MB)…", "Obtendo yt-dlp (~15 MB)…");
        Add("vid_added", "已加入下载队列：{0}", "Added to queue: {0}", "Добавлено в очередь: {0}", "Ajouté à la file : {0}", "Zur Warteschlange hinzugefügt: {0}", "أُضيف إلى قائمة الانتظار: {0}", "Añadido a la cola: {0}", "Adicionado à fila: {0}");
        Add("vid_container_hint", "音视频分离的清晰度需要 ffmpeg 合并，首次会一起获取（约 80MB）。", "Separate audio/video needs ffmpeg, fetched on first use (~80 MB).", "Для раздельных дорожек нужен ffmpeg, загрузится при первом использовании (~80 МБ).", "La fusion audio/vidéo nécessite ffmpeg, téléchargé au premier usage (~80 Mo).", "Getrennte Spuren brauchen ffmpeg, beim ersten Mal geladen (~80 MB).", "دمج الصوت والفيديو يحتاج ffmpeg، يُنزَّل عند أول استخدام (~80 ميغابايت).", "La fusión audio/vídeo requiere ffmpeg, descargado al primer uso (~80 MB).", "A fusão áudio/vídeo requer ffmpeg, baixado no primeiro uso (~80 MB).");
        Add("vid_ffmpeg_ask", "这个清晰度需要 ffmpeg 合并音视频，首次使用需下载约 150MB，继续吗？", "This quality needs ffmpeg to merge audio/video (~150 MB on first use). Continue?", "Для этого качества нужен ffmpeg (~150 МБ при первом использовании). Продолжить?", "Cette qualité nécessite ffmpeg (~150 Mo au premier usage). Continuer ?", "Diese Qualität braucht ffmpeg (~150 MB beim ersten Mal). Fortfahren?", "هذه الجودة تحتاج ffmpeg ‏(~150 ميغابايت عند أول استخدام). هل تريد المتابعة؟", "Esta calidad requiere ffmpeg (~150 MB la primera vez). ¿Continuar?", "Esta qualidade exige ffmpeg (~150 MB no primeiro uso). Continuar?");
        Add("vid_downloading_tool", "正在获取组件… {0}", "Fetching component… {0}", "Загрузка компонента… {0}", "Téléchargement du composant… {0}", "Komponente wird geladen… {0}", "جارٍ تنزيل المكوّن… {0}", "Obteniendo componente… {0}", "Obtendo componente… {0}");

        // 跨平台桌面端（Avalonia）
        Add("st_queued", "排队", "Queued", "В очереди", "En file d'attente", "In Warteschlange", "في الانتظار", "En cola", "Na fila");
        Add("st_downloading", "下载中", "Downloading", "Загрузка", "Téléchargement", "Wird geladen", "جارٍ التنزيل", "Descargando", "Baixando");
        Add("st_paused", "已暂停", "Paused", "Приостановлено", "En pause", "Pausiert", "متوقف مؤقتًا", "Pausado", "Pausado");
        Add("st_completed", "已完成", "Completed", "Готово", "Terminé", "Abgeschlossen", "مكتمل", "Completado", "Concluído");
        Add("st_failed", "失败", "Failed", "Ошибка", "Échec", "Fehlgeschlagen", "فشل", "Fallido", "Falhou");
        Add("st_canceled", "已取消", "Canceled", "Отменено", "Annulé", "Abgebrochen", "أُلغي", "Cancelado", "Cancelado");
        Add("st_connecting", "连接中", "Connecting", "Подключение", "Connexion", "Verbinde", "جارٍ الاتصال", "Conectando", "Conectando");
        Add("st_seeding", "做种中", "Seeding", "Раздача", "Partage", "Seede", "جارٍ البذر", "Sembrando", "Semeando");
        Add("cat_all", "全部", "All", "Все", "Tout", "Alle", "الكل", "Todo", "Todos");
        Add("cat_active", "下载中", "Active", "Активные", "En cours", "Aktiv", "نشط", "Activos", "Ativos");
        Add("cat_queued", "队列", "Queue", "Очередь", "File d'attente", "Warteschlange", "قائمة الانتظار", "Cola", "Fila");
        Add("cat_done", "已完成", "Completed", "Готовые", "Terminés", "Fertig", "مكتملة", "Completados", "Concluídos");
        Add("cat_problem", "失败", "Problems", "Сбои", "Échecs", "Fehler", "مشاكل", "Fallos", "Falhas");
        Add("dl_add", "开始下载", "Download", "Скачать", "Télécharger", "Herunterladen", "تنزيل", "Descargar", "Baixar");
        Add("dl_url", "粘贴下载链接或 magnet，回车开始", "Paste a URL or magnet, press Enter", "Вставьте ссылку или magnet и нажмите Enter", "Collez un lien ou un magnet puis Entrée", "Link oder Magnet einfügen und Enter drücken", "الصق رابطًا أو مغناطيسًا ثم اضغط Enter", "Pega un enlace o magnet y pulsa Enter", "Cole um link ou magnet e pressione Enter");
        Add("dl_open", "打开目录", "Open folder", "Открыть папку", "Ouvrir le dossier", "Ordner öffnen", "فتح المجلد", "Abrir carpeta", "Abrir pasta");
        Add("dl_search", "搜索文件名或链接…", "Search name or link…", "Поиск по имени или ссылке…", "Rechercher un nom ou un lien…", "Name oder Link suchen…", "ابحث بالاسم أو الرابط…", "Buscar nombre o enlace…", "Pesquisar nome ou link…");
        Add("dl_remove", "移除", "Remove", "Удалить", "Retirer", "Entfernen", "إزالة", "Quitar", "Remover");
        Add("cat_title", "分类", "Categories", "Категории", "Catégories", "Kategorien", "الفئات", "Categorías", "Categorias");
        Add("total_speed", "实时总速度", "Total speed", "Общая скорость", "Vitesse totale", "Gesamtgeschwindigkeit", "السرعة الإجمالية", "Velocidad total", "Velocidade total");
        Add("empty_title", "还没有下载任务", "No downloads yet", "Задач пока нет", "Aucun téléchargement", "Noch keine Downloads", "لا توجد تنزيلات", "Aún no hay descargas", "Nenhum download ainda");
        Add("empty_hint", "粘贴链接，或从浏览器扩展推送", "Paste a link, or push from the browser extension", "Вставьте ссылку или отправьте из расширения", "Collez un lien ou envoyez-le depuis l'extension", "Link einfügen oder aus der Browser-Erweiterung senden", "الصق رابطًا أو أرسله من إضافة المتصفح", "Pega un enlace o envíalo desde la extensión", "Cole um link ou envie pela extensão");
        Add("batch", "批量链接", "Batch", "Списком", "En lot", "Stapel", "دفعة", "Lote", "Lote");
        Add("invalid_url", "链接无效", "Invalid link", "Неверная ссылка", "Lien invalide", "Ungültiger Link", "رابط غير صالح", "Enlace no válido", "Link inválido");
        Add("added", "已加入队列", "Added to queue", "Добавлено", "Ajouté à la file", "Hinzugefügt", "أُضيف إلى قائمة الانتظار", "Añadido a la cola", "Adicionado à fila");
        Add("col_file", "文件", "File", "Файл", "Fichier", "Datei", "الملف", "Archivo", "Arquivo");
        Add("col_progress", "进度", "Progress", "Прогресс", "Progression", "Fortschritt", "التقدم", "Progreso", "Progresso");
        Add("col_speed", "速度", "Speed", "Скорость", "Vitesse", "Geschwindigkeit", "السرعة", "Velocidad", "Velocidade");
        Add("col_status", "状态", "Status", "Статус", "État", "Status", "الحالة", "Estado", "Status");
        Add("col_action", "操作", "Actions", "Действия", "Actions", "Aktionen", "الإجراءات", "Acciones", "Ações");

        // 安装包安全提醒
        Add("risk_col_safety", "安全", "Safety", "Безопасность", "Sécurité", "Sicherheit", "الأمان", "Seguridad", "Segurança");
        Add("risk_safe", "安全", "Safe", "Безопасно", "Sûr", "Sicher", "آمن", "Seguro", "Seguro");
        Add("risk_notice", "提示", "Note", "Заметка", "Note", "Hinweis", "ملاحظة", "Aviso", "Aviso");
        Add("risk_warn", "风险", "Risk", "Риск", "Risque", "Risiko", "خطر", "Riesgo", "Risco");
        Add("risk_danger", "危险", "Danger", "Опасно", "Danger", "Gefahr", "خطر شديد", "Peligro", "Perigo");
        Add("risk_tip", "点击查看检测详情", "Click for details", "Нажмите для подробностей", "Cliquez pour les détails", "Für Details klicken", "انقر لعرض التفاصيل", "Haz clic para ver detalles", "Clique para ver detalhes");
        Add("risk_reason_portal", "来自第三方下载站 {0}：这类站点常重新打包安装包并夹带其他软件", "Downloaded from the third-party portal {0}, which often repackages installers and bundles extra software", "Источник — сторонний портал {0}: такие сайты часто пересобирают установщики и добавляют посторонние программы", "Provient du portail tiers {0}, qui reconditionne souvent les installateurs et y ajoute des logiciels", "Von der Drittanbieter-Seite {0}: solche Portale packen Installer oft neu und bündeln zusätzliche Software", "من موقع تنزيل طرف ثالث {0}، وغالبًا يعيد تجميع المثبّتات ويضيف برامج أخرى", "Proviene del portal de terceros {0}, que suele reempaquetar instaladores y añadir software adicional", "Vem do portal de terceiros {0}, que costuma reempacotar instaladores e incluir software extra");
        Add("risk_reason_unsigned", "安装包没有数字签名，无法验证发布者", "The installer is not digitally signed, so its publisher cannot be verified", "Установщик не подписан цифровой подписью, издателя проверить нельзя", "L'installateur n'est pas signé numériquement, son éditeur n'est pas vérifiable", "Der Installer ist nicht digital signiert, der Herausgeber ist nicht überprüfbar", "المثبّت غير موقّع رقميًا، لذا لا يمكن التحقق من الناشر", "El instalador no tiene firma digital, no se puede verificar al editor", "O instalador não tem assinatura digital, não é possível verificar o editor");
        Add("risk_reason_portal_unsigned", "第三方下载站 + 无数字签名，安装包很可能已被重新打包", "Third-party portal plus no digital signature: the installer was most likely repackaged", "Сторонний портал и отсутствие подписи: установщик, скорее всего, пересобран", "Portail tiers et absence de signature : l'installateur a probablement été reconditionné", "Drittanbieter-Seite und keine Signatur: der Installer wurde wahrscheinlich neu gepackt", "موقع طرف ثالث وبدون توقيع رقمي: من المرجح أن المثبّت أعيد تجميعه", "Portal de terceros y sin firma digital: el instalador probablemente fue reempaquetado", "Portal de terceiros e sem assinatura: o instalador provavelmente foi reempacotado");
        Add("risk_reason_bundled", "安装包内发现常见捆绑软件：{0}", "Common bundled software found inside: {0}", "Внутри найдены типичные навязанные программы: {0}", "Logiciels groupés détectés : {0}", "Typische mitgelieferte Software gefunden: {0}", "تم العثور على برامج مرفقة شائعة: {0}", "Se encontró software empaquetado habitual: {0}", "Software empacotado comum encontrado: {0}");
        Add("risk_reason_multi", "压缩包内含 {0} 个安装程序，可能夹带额外软件", "The archive contains {0} installers and may bundle extra software", "В архиве {0} установщиков — возможно, с лишними программами", "L'archive contient {0} installateurs et peut inclure des logiciels en trop", "Das Archiv enthält {0} Installer und evtl. zusätzliche Software", "يحتوي الأرشيف على {0} مثبّتات وقد يضم برامج إضافية", "El archivo contiene {0} instaladores y puede incluir software extra", "O arquivo contém {0} instaladores e pode incluir software extra");
        Add("risk_reason_signed", "已检测到数字签名：{0}", "Digitally signed by {0}", "Цифровая подпись: {0}", "Signé numériquement par {0}", "Digital signiert von {0}", "موقّع رقميًا بواسطة {0}", "Firmado digitalmente por {0}", "Assinado digitalmente por {0}");
        Add("risk_pre_title", "检测到安装包风险", "Installer risk detected", "Обнаружен риск в установщике", "Risque détecté dans l'installateur", "Risiko im Installer erkannt", "تم اكتشاف خطر في المثبّت", "Riesgo detectado en el instalador", "Risco detectado no instalador");
        Add("risk_pre_body", "该链接很可能会下载到夹带其他软件的安装包，建议优先到软件官网下载。\n\n是否仍然继续下载？", "This link will likely give you an installer bundled with extra software. Downloading from the vendor's official site is safer.\n\nContinue anyway?", "По этой ссылке, скорее всего, придёт установщик с навязанными программами. Надёжнее скачать с официального сайта.\n\nВсё равно продолжить?", "Ce lien risque de fournir un installateur avec des logiciels indésirables. Il vaut mieux passer par le site officiel.\n\nContinuer quand même ?", "Dieser Link liefert wahrscheinlich einen Installer mit zusätzlicher Software. Besser von der Herstellerseite laden.\n\nTrotzdem fortfahren?", "من المرجح أن يعطيك هذا الرابط مثبّتًا مع برامج إضافية. الأفضل التنزيل من الموقع الرسمي.\n\nهل تريد المتابعة؟", "Este enlace probablemente descargue un instalador con software adicional. Es mejor usar la web oficial.\n\n¿Continuar de todos modos?", "Este link provavelmente traz um instalador com software extra. É melhor baixar do site oficial.\n\nContinuar mesmo assim?");
        Add("risk_post_title", "下载完成，但安装包有风险", "Download finished — installer looks risky", "Загрузка завершена, но установщик подозрителен", "Téléchargement terminé, mais l'installateur est risqué", "Download fertig, aber der Installer ist riskant", "اكتمل التنزيل، لكن المثبّت يحمل مخاطر", "Descarga completada, pero el instalador es riesgoso", "Download concluído, mas o instalador é arriscado");
        Add("risk_post_body", "安装时建议选择「自定义安装」，逐项取消勾选附带的软件。\n\n是否打开文件所在文件夹？", "During setup choose Custom install and clear any extra bundled software.\n\nOpen the containing folder?", "При установке выберите «Выборочная установка» и снимите галочки с лишних программ.\n\nОткрыть папку с файлом?", "À l'installation, choisissez « Personnalisée » et décochez les logiciels indésirables.\n\nOuvrir le dossier du fichier ?", "Bei der Installation „Benutzerdefiniert“ wählen und Zusatzsoftware abwählen.\n\nOrdner öffnen?", "أثناء التثبيت اختر «تثبيت مخصص» وألغِ تحديد البرامج الإضافية.\n\nهل تريد فتح مجلد الملف؟", "Durante la instalación elige «Personalizada» y desmarca el software adicional.\n\n¿Abrir la carpeta del archivo?", "Na instalação escolha «Personalizada» e desmarque o software extra.\n\nAbrir a pasta do arquivo?");
        Add("risk_btn_continue", "仍然继续", "Continue anyway", "Всё равно продолжить", "Continuer", "Trotzdem fortfahren", "المتابعة على أي حال", "Continuar igualmente", "Continuar mesmo assim");
        Add("risk_btn_open_folder", "打开文件夹", "Open folder", "Открыть папку", "Ouvrir le dossier", "Ordner öffnen", "فتح المجلد", "Abrir carpeta", "Abrir pasta");
        Add("risk_detail_title", "安装包检测详情", "Installer check details", "Детали проверки установщика", "Détails du contrôle", "Prüfdetails", "تفاصيل الفحص", "Detalles de la comprobación", "Detalhes da verificação");
        Add("risk_setting", "下载安装包时提醒捆绑软件风险", "Warn about bundled software in installers", "Предупреждать о навязанных программах", "Avertir des logiciels groupés", "Vor gebündelter Software warnen", "التنبيه إلى البرامج المرفقة", "Avisar de software empaquetado", "Avisar sobre software empacotado");
        Add("risk_safe_tip", "未发现明显的捆绑软件迹象", "No obvious bundled software found", "Явных навязанных программ не найдено", "Aucun logiciel groupé évident", "Keine offensichtliche Zusatzsoftware", "لم يتم العثور على برامج مرفقة واضحة", "No se encontró software empaquetado evidente", "Nenhum software empacotado óbvio");

        return table;
    }
}
