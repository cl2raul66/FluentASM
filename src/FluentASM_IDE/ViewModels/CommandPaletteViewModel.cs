using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM.Lsp;
using FluentASM.Lsp.Diagnostics;
using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// Estado y catálogo de la paleta de comandos y ayuda. Filtra el catálogo y,
/// cuando el usuario elige un comando, publica
/// <see cref="PaletteCommandExecutedMessage"/> para que el shell decida la
/// acción concreta.
/// <para>
/// Los nombres de los comandos están en inglés y sus descripciones visibles en
/// español, igual que el resto de la interfaz.
/// </para>
/// </summary>
public partial class CommandPaletteViewModel : UiThreadRecipient,
    IRecipient<DocumentUriChangedMessage>,
    IRecipient<DocumentStateChangedMessage>,
    IRecipient<CursorPositionChangedMessage>,
    IRecipient<ProjectPresentationChangedMessage>,
    IRecipient<ThemeChangedMessage>,
    IRecipient<StatusDockViewModeChangedMessage>
{
    private const int MaxMostUsedCommands = 5;

    private readonly ILanguageService _languageService;
    private readonly IncidentRecorder _incidentRecorder;
    private readonly Dictionary<string, int> _usageCounts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contextualCommands = new(StringComparer.Ordinal);
    private string _documentUri = "file:///";
    private bool _hasProject;
    private bool _hasDocument;
    private int _caretLine = 1;
    private int _caretColumn = 1;
    private CommandPaletteItem? _statusDockViewCommand;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string CommandQuery { get; set; } = "/";

    public ObservableCollection<CommandPaletteItem> AllCommands { get; } = [];

    public ObservableCollection<CommandPaletteItem> FilteredCommands { get; } = [];

    public CommandPaletteViewModel(
        ILanguageService languageService,
        IncidentRecorder incidentRecorder,
        IMessenger messenger)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(languageService);
        ArgumentNullException.ThrowIfNull(incidentRecorder);

        _languageService = languageService;
        _incidentRecorder = incidentRecorder;

        InitializeCommands();
        IsActive = true;
    }

    /// <summary>Abre la paleta de comandos (Ctrl+/).</summary>
    public void OpenCommands()
    {
        RefreshContextualCommands();
        CommandQuery = "/";
        FilterCommands(CommandQuery);
        IsOpen = true;
        Messenger.Send(new PaletteOpenedMessage());
    }

    /// <summary>Abre la paleta con un prefijo ya escrito (por ejemplo, «/»).</summary>
    public void OpenWithPrefix(string prefix)
    {
        RefreshContextualCommands();
        CommandQuery = prefix;
        FilterCommands(CommandQuery);
        IsOpen = true;
        Messenger.Send(new PaletteOpenedMessage());
    }

    /// <summary>Cierra la paleta sin ejecutar ningún comando.</summary>
    public void Close() => IsOpen = false;

    /// <summary>
    /// Cierra la paleta y notifica al shell qué elemento se ha elegido.
    /// </summary>
    public void Execute(CommandPaletteItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsCommand && TryGetUnavailableMessage(item.Command, out string? unavailable))
        {
            Messenger.Send(new StatusTextChangedMessage(unavailable!));
            IsOpen = false;
            return;
        }

        if (item.IsCommand)
        {
            _usageCounts[item.Command] = _usageCounts.GetValueOrDefault(item.Command) + 1;
        }

        IsOpen = false;
        Messenger.Send(new PaletteCommandExecutedMessage(item));
    }

    /// <summary>Ejecuta un comando por su texto (usado por atajos del editor).</summary>
    public void ExecuteCommand(string command)
    {
        CommandPaletteItem? item = AllCommands.FirstOrDefault(candidate =>
            string.Equals(candidate.Command, command, StringComparison.OrdinalIgnoreCase));

        if (item is not null)
        {
            Execute(item);
        }
    }

    /// <summary>
    /// Indica si un comando está bloqueado por el contexto actual y, en ese
    /// caso, devuelve el motivo que debe mostrarse en el dock.
    /// </summary>
    public bool TryGetUnavailableMessage(string command, out string? message)
    {
        CommandPaletteItem? item = AllCommands.FirstOrDefault(candidate =>
            string.Equals(candidate.Command, command, StringComparison.OrdinalIgnoreCase));

        if (item is null || item.IsApplicable(_hasProject, _hasDocument))
        {
            message = null;
            return false;
        }

        message = BuildUnavailableMessage(item.Command);
        return true;
    }

    private void RefreshContextualCommands()
    {
        _contextualCommands.Clear();
        if (!_hasDocument)
        {
            return;
        }

        var caret = new Position(Math.Max(0, _caretLine - 1), Math.Max(0, _caretColumn - 1));
        foreach (ContextualCommand command in _languageService.GetContextualCommands(_documentUri, caret))
        {
            _contextualCommands.Add(command.Name);
        }
    }

    private bool IsCommandVisible(CommandPaletteItem command) =>
        command.IsApplicable(_hasProject, _hasDocument)
        && (!command.RequiresCaretContext || _contextualCommands.Contains(command.Command));

    private static string BuildUnavailableMessage(string command) => command switch
    {
        ShellCommands.Build => "Compilación no disponible: abre un proyecto FluentASM.",
        ShellCommands.Run => "Ejecución no disponible: abre un proyecto FluentASM.",
        ShellCommands.Save => "Guardado no disponible: no hay documento activo.",
        "/format" => "Formateo no disponible: no hay documento activo.",
        "/revalidate" => "Revalidación no disponible: no hay documento activo.",
        "/outline" or ShellCommands.Symbols =>
            "Navegación de símbolos no disponible: no hay documento activo.",
        ShellCommands.GenerateRoutineFromReference =>
            "Generación de rutinas no disponible: sitúa el cursor sobre el nombre de una rutina faltante.",
        ShellCommands.ToggleComment =>
            "Comentar o descomentar no disponible: no hay documento activo.",
        _ => $"El comando {command} no está disponible en este contexto."
    };

    /// <summary>
    /// Sustituye la lista visible por los últimos sucesos registrados.
    /// </summary>
    /// <param name="unavailable">
    /// <see langword="true"/> si el registro existe pero no se pudo leer porque
    /// otro proceso lo mantiene bloqueado.
    /// </param>
    /// <returns>
    /// <see langword="true"/> si se mostraron sucesos; <see langword="false"/>
    /// si el registro está vacío o no se pudo leer.
    /// </returns>
    public bool ShowEventsLog(out bool unavailable)
    {
        bool read = _incidentRecorder.TryReadCurrentLog(out List<IncidentEntry> incidents);
        unavailable = !read;
        if (!read || incidents.Count == 0)
        {
            return false;
        }

        // Se fija el texto antes de poblar: el cambio de CommandQuery dispara
        // el filtrado normal y después se sustituye por los sucesos.
        CommandQuery = "/events";
        FilteredCommands.Clear();
        foreach (var incident in incidents.TakeLast(20).Reverse())
        {
            string time = incident.TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
            string levelIcon = incident.Level switch
            {
                IncidentLevel.Error => "❌ ",
                IncidentLevel.Warning => "⚠️ ",
                _ => "ℹ️ "
            };

            FilteredCommands.Add(new CommandPaletteItem
            {
                Command = $"{levelIcon}[{time}] {incident.Code}",
                Description = incident.Message,
                Shortcut = incident.Source,
                Category = "Sucesos",
                Icon = incident.Level is IncidentLevel.Error
                    ? FluentIconKind.Error
                    : (incident.Level is IncidentLevel.Warning ? FluentIconKind.Warning : FluentIconKind.Info),
                IconColorKey = incident.Level is IncidentLevel.Error
                    ? "SeverityErrorBrush"
                    : (incident.Level is IncidentLevel.Warning ? "SeverityWarningBrush" : "CategoryVerbBrush"),
                IsActive = false,
                IsCommand = false
            });
        }

        if (FilteredCommands.Count > 0)
        {
            FilteredCommands[0].IsActive = true;
        }

        IsOpen = true;
        Messenger.Send(new PaletteOpenedMessage());
        return true;
    }

    partial void OnCommandQueryChanged(string value) => FilterCommands(value);

    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
        {
            // El editor solo puede reabrir el overlay de sugerencias cuando la
            // paleta ya está cerrada.
            Messenger.Send(new PaletteClosedMessage());
        }
    }

    void IRecipient<DocumentUriChangedMessage>.Receive(DocumentUriChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _documentUri = message.DocumentUri;
            _contextualCommands.Clear();
            if (IsOpen)
            {
                RefreshContextualCommands();
                RefreshForContext();
            }
        });
    }

    void IRecipient<DocumentStateChangedMessage>.Receive(DocumentStateChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _hasDocument = message.HasDocument;
            _contextualCommands.Clear();
            if (IsOpen)
            {
                RefreshContextualCommands();
            }

            RefreshForContext();
        });
    }

    void IRecipient<CursorPositionChangedMessage>.Receive(CursorPositionChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _caretLine = message.Line;
            _caretColumn = message.Column;
            if (!IsOpen)
            {
                return;
            }

            RefreshContextualCommands();
            FilterCommands(CommandQuery);
        });
    }

    void IRecipient<ProjectPresentationChangedMessage>.Receive(
        ProjectPresentationChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            _hasProject = message.HasProject;
            if (!_hasProject)
            {
                // Un documento solo puede existir dentro de un proyecto: al
                // cerrar el último, tampoco hay comandos de edición válidos.
                _hasDocument = false;
            }

            RefreshForContext();
        });
    }

    void IRecipient<ThemeChangedMessage>.Receive(ThemeChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            foreach (var command in AllCommands)
            {
                command.RefreshTheme();
            }
        });
    }

    void IRecipient<StatusDockViewModeChangedMessage>.Receive(
        StatusDockViewModeChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() =>
        {
            if (_statusDockViewCommand is null)
            {
                return;
            }

            _statusDockViewCommand.Description =
                message.ViewMode == StatusDockViewMode.Normal
                    ? "Vista del dock: Normal. Activar Compacta"
                    : "Vista del dock: Compacta. Activar Normal";
            _statusDockViewCommand.Icon = message.ViewMode == StatusDockViewMode.Normal
                ? FluentIconKind.TextDensity
                : FluentIconKind.TextDescription;
        });
    }

    private void RefreshForContext()
    {
        if (IsOpen)
        {
            FilterCommands(CommandQuery);
        }
    }

    private void FilterCommands(string query)
    {
        FilteredCommands.Clear();
        var trimmed = (query ?? string.Empty).Trim();

        // Prefijo @: mostrar símbolos del documento en lugar de comandos.
        if (trimmed.StartsWith('@'))
        {
            if (!_hasDocument)
            {
                AddMessage("Sin documento", "Abre un proyecto para navegar por símbolos.");
                ResetActiveItem();
                return;
            }

            var symbolQuery = trimmed.Length > 1 ? trimmed[1..] : string.Empty;
            FilterSymbols(symbolQuery);
            if (FilteredCommands.Count == 0)
            {
                AddMessage("Sin símbolos", "El documento no tiene símbolos que coincidan.");
            }

            ResetActiveItem();
            return;
        }

        // Vista inicial: secciones «Más usados» y «Todos». Al escribir en el
        // filtro se muestra una única lista plana con las coincidencias.
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed == "/")
        {
            BuildCommandsOverview();
            ResetActiveItem();
            return;
        }

        foreach (var command in AllCommands)
        {
            if (!IsCommandVisible(command))
            {
                continue;
            }

            if (command.Command.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                command.Description.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                command.Category.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                FilteredCommands.Add(command);
            }
        }

        if (FilteredCommands.Count == 0)
        {
            AddMessage("Sin resultados", "No hay comandos que coincidan con el filtro.");
        }

        ResetActiveItem();
    }

    /// <summary>
    /// Construye la vista inicial de comandos con «Más usados» y «Todos», sin
    /// repetir en la segunda sección los comandos de la primera.
    /// </summary>
    private void BuildCommandsOverview()
    {
        IReadOnlyList<CommandPaletteItem> mostUsed = GetMostUsedCommands();
        var alreadyShown = new HashSet<CommandPaletteItem>(mostUsed);

        if (mostUsed.Count > 0)
        {
            AddSectionHeader("Más usados");
            foreach (CommandPaletteItem command in mostUsed)
            {
                FilteredCommands.Add(command);
            }
        }

        AddSectionHeader("Todos");
        foreach (CommandPaletteItem command in AllCommands)
        {
            // La ayuda y la referencia se consultan escribiendo: no compiten
            // con las acciones en la vista inicial.
            if (command.IsReference)
            {
                continue;
            }

            if (IsCommandVisible(command) && !alreadyShown.Contains(command))
            {
                FilteredCommands.Add(command);
            }
        }
    }

    private IReadOnlyList<CommandPaletteItem> GetMostUsedCommands()
    {
        return AllCommands
            .Where(command => command.IsCommand
                && IsCommandVisible(command)
                && _usageCounts.GetValueOrDefault(command.Command) > 0)
            .OrderByDescending(command => _usageCounts.GetValueOrDefault(command.Command))
            .ThenBy(command => AllCommands.IndexOf(command))
            .Take(MaxMostUsedCommands)
            .ToList();
    }

    private void AddSectionHeader(string title)
    {
        FilteredCommands.Add(new CommandPaletteItem
        {
            Command = title,
            Category = "Sección",
            IsCommand = false,
            IsSectionHeader = true,
            IsSelectable = false
        });
    }

    private void AddMessage(string title, string description)
    {
        FilteredCommands.Add(new CommandPaletteItem
        {
            Command = title,
            Description = description,
            Category = "Información",
            Icon = FluentIconKind.Info,
            IconColorKey = "PaletteInfoBrush",
            IsCommand = false,
            IsSelectable = false
        });
    }

    private void ResetActiveItem()
    {
        foreach (CommandPaletteItem item in FilteredCommands)
        {
            item.IsActive = false;
        }

        CommandPaletteItem? first = FilteredCommands.FirstOrDefault(item => item.IsSelectable);
        if (first is not null)
        {
            first.IsActive = true;
        }
    }

    private void FilterSymbols(string query)
    {
        var symbols = _languageService.GetDocumentSymbols(_documentUri);
        var trimmed = (query ?? string.Empty).Trim();

        foreach (var symbol in symbols)
        {
            if (MatchesSymbol(symbol, trimmed))
            {
                AddSymbolToPalette(symbol, 0);
            }
        }
    }

    private static bool MatchesSymbol(DocumentSymbol symbol, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return symbol.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (symbol.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void AddSymbolToPalette(DocumentSymbol symbol, int indentLevel)
    {
        var indent = new string(' ', indentLevel * 2);
        string kindLabel = symbol.Kind switch
        {
            SymbolKind.Function => "ƒ ",
            SymbolKind.Field => "• ",
            SymbolKind.Method => "▶ ",
            _ => ""
        };

        FilteredCommands.Add(new CommandPaletteItem
        {
            Command = indent + kindLabel + symbol.Name,
            Description = symbol.Detail ?? string.Empty,
            Shortcut = "",
            Category = "Símbolos (@)",
            Icon = symbol.Kind is SymbolKind.Function ? FluentIconKind.Symbols : FluentIconKind.Info,
            IconColorKey = symbol.Kind is SymbolKind.Function ? "CategoryRegisterBrush" : "PaletteInfoBrush",
            IsActive = false,
            IsCommand = false
        });

        if (symbol.Children is { Count: > 0 } children)
        {
            foreach (var child in children)
            {
                AddSymbolToPalette(child, indentLevel + 1);
            }
        }
    }

    private void InitializeCommands()
    {
        AllCommands.Clear();

        // Comandos reales disponibles en Fase 0. Nombre en inglés, descripción
        // en español y atajos escritos para teclado inglés.
        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/revalidate",
            Context = CommandContext.Document,
            Description = "Volver a validar el documento con el LSP en memoria",
            Shortcut = "",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Sync,
            IconColorKey = "CategoryVerbBrush",
            IsActive = true,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/open",
            Description = "Abrir carpeta de proyecto o archivo .fproj / .fasm",
            Shortcut = "Ctrl+O",
            Category = "Comandos (/)",
            Icon = FluentIconKind.FolderOpen,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/save",
            Context = CommandContext.Document,
            Description = "Guardar el archivo fuente actual (.fasm)",
            Shortcut = "Ctrl+S",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Save,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/format",
            Context = CommandContext.Document,
            Description = "Formatear el documento o la selección con el Pacto v1",
            Shortcut = "Ctrl+K, Ctrl+D",
            Category = "Comandos (/)",
            Icon = FluentIconKind.TextFormat,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = ShellCommands.GenerateRoutineFromReference,
            Context = CommandContext.Document,
            RequiresCaretContext = true,
            Description = "Generar la rutina faltante referenciada bajo el cursor",
            Shortcut = "",
            Category = "Comandos (/)",
            Icon = FluentIconKind.DocumentEdit,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = ShellCommands.ToggleComment,
            Context = CommandContext.Document,
            Description = "Comentar o descomentar la línea o las líneas seleccionadas (//)",
            Shortcut = "Ctrl+K, Ctrl+C",
            Category = "Comandos (/)",
            Icon = FluentIconKind.DocumentEdit,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/outline",
            Context = CommandContext.Document,
            Description = "Mostrar el outline de símbolos del documento",
            Shortcut = "",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Outline,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/symbols",
            Context = CommandContext.Document,
            Description = "Navegar a símbolo (datos, rutinas, etiquetas) — Ctrl+Shift+O",
            Shortcut = "Ctrl+Shift+O",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Symbols,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/events",
            Description = "Ver el registro de sucesos (incidentes internos, errores de mapeo, FASM9xxx)",
            Shortcut = "",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Timeline,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/build",
            Context = CommandContext.Project,
            Description = "Compilar el proyecto y generar la imagen .x64",
            Shortcut = "Ctrl+B",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Code,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "/run",
            Context = CommandContext.Project,
            Description = "Compilar el proyecto y arrancarlo en QEMU",
            Shortcut = "F5",
            Category = "Comandos (/)",
            Icon = FluentIconKind.Play,
            IconColorKey = "CategoryRegisterBrush",
            IsActive = false,
            IsCommand = true
        });

        _statusDockViewCommand = new CommandPaletteItem
        {
            Command = "/statusdock-view",
            Description = "Vista del dock: Normal. Activar Compacta",
            Shortcut = "",
            Category = "Comandos (/)",
            Icon = FluentIconKind.TextDensity,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = true
        };
        AllCommands.Add(_statusDockViewCommand);

        // Referencia rápida de la sintaxis canónica.
        AllCommands.Add(new CommandPaletteItem
        {
            Command = "gpr0..gpr15",
            Description = "Registro unificado x64 y porciones (:32, :16, :8, :8..15; :8..15 solo en gpr0–gpr3)",
            Shortcut = "",
            Category = "Ayuda y Referencia",
            Icon = FluentIconKind.Register,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = false,
            IsReference = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "Ipr.flowJump / Ipr.flowCall / Ipr.flowStackJump",
            Description = "Control de flujo estructurado sobre el puntero de instrucción",
            Shortcut = "",
            Category = "Ayuda y Referencia",
            Icon = FluentIconKind.Branch,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = false,
            IsReference = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = "frf.zero / frf.carry / frf.overflow / frf.parity...",
            Description = "Banderas de condición para saltos fluidos condicionales",
            Shortcut = "",
            Category = "Ayuda y Referencia",
            Icon = FluentIconKind.Flag,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = false,
            IsReference = true
        });

        AllCommands.Add(new CommandPaletteItem
        {
            Command = ".data(dt -> { ... })",
            Description = "Declaración de datos con dt.define y capacidad explícita byte:N",
            Shortcut = "",
            Category = "Ayuda y Referencia",
            Icon = FluentIconKind.Database,
            IconColorKey = "CategoryVerbBrush",
            IsActive = false,
            IsCommand = false,
            IsReference = true
        });

        FilterCommands("/");
    }
}
