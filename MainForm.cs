using System.Globalization;

namespace PopulationFit;

internal sealed class MainForm : Form
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly Color Ink = Color.FromArgb(32, 44, 60);
    private static readonly Color Error = Color.FromArgb(170, 40, 40);
    private static readonly Color PreferredRow = Color.FromArgb(232, 243, 252);

    private readonly DataGridView input = CreateGrid();
    private readonly DataGridView comparison = CreateGrid();
    private readonly FitPlot plot = new() { Dock = DockStyle.Fill };
    private readonly Label status = CreateLabel("", Color.DimGray);
    private readonly Label formula = CreateLabel("", Ink, bold: true, fontSize: 12.5f);
    private readonly Label coefficients = CreateLabel("", Ink, fontSize: 11.5f);
    private readonly Label selectionNote = CreateLabel("", Color.DimGray, fontSize: 10.5f);
    private readonly Dictionary<ModelKind, CheckBox> modelVisibility = new();
    private Fit[] currentFits = [];
    private readonly Label forecast = CreateLabel("", FitPlot.ForecastColor, bold: true);
    private bool updatingInput;
    private Fit? bestFit;

    public MainForm()
    {
        Text = "Подбор эмпирической зависимости";
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(244, 247, 251);
        ForeColor = Ink;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(980, 730);
        ClientSize = new Size(1160, 738);
        StartPosition = FormStartPosition.CenterScreen;

        var menu = new MenuStrip();
        menu.Items.Add("Рассчитать", null, (_, _) => Calculate());
        menu.Items.Add("Очистить", null, (_, _) => ClearInput());
        MainMenuStrip = menu;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(15), ColumnCount = 2, RowCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 495));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 310));
        left.Controls.Add(BuildInput(), 0, 0);
        left.Controls.Add(BuildResults(), 0, 1);
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(BuildGraph(), 1, 0);

        Controls.Add(root);
        Controls.Add(menu);

        input.CellValueChanged += (_, _) => InvalidateResult();
        input.RowsRemoved += (_, _) => InvalidateResult();
        comparison.CurrentCellChanged += (_, _) => ShowSelectedFit();
        LoadSample();
    }

    private GroupBox BuildInput()
    {
        var group = CreateGroup("Исходные данные", Padding.Empty);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        panel.Controls.Add(CreateLabel("Новые данные введите в пустую строку.", Color.DimGray), 0, 0);

        input.AccessibleName = "Таблица наблюдений";
        input.AllowUserToAddRows = true;
        input.AllowUserToDeleteRows = true;
        input.RowHeadersVisible = true;
        input.RowHeadersWidth = 30;
        input.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
        input.RowTemplate.Height = 22;
        input.Columns.Add(CreateColumn("Год (x)", 38));
        input.Columns.Add(CreateColumn("Число жителей (y)", 62));
        panel.Controls.Add(input, 0, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.Add(CreateButton("Пример", (_, _) => LoadSample()));
        actions.Controls.Add(CreateButton("Удалить строку", (_, _) => RemoveCurrentRow()));
        actions.Controls.Add(CreateButton("Случайные данные", (_, _) => LoadRandom()));
        panel.Controls.Add(actions, 0, 2);

        status.AccessibleRole = AccessibleRole.StatusBar;
        panel.Controls.Add(status, 0, 3);
        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildResults()
    {
        var group = CreateGroup("Результаты расчёта", new Padding(0, 12, 0, 0));
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 129));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(formula, 0, 0);
        panel.Controls.Add(coefficients, 0, 1);
        comparison.AccessibleName = "Таблица сравнения моделей";
        comparison.ReadOnly = true;
        comparison.Font = new Font(Font.FontFamily, 10.5f);
        comparison.ColumnHeadersDefaultCellStyle.Font = new Font(Font.FontFamily, 10f);
        comparison.ColumnHeadersHeight = 30;
        comparison.RowTemplate.Height = 31;
        comparison.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        comparison.MultiSelect = false;
        comparison.Columns.Add(CreateColumn("Модель", 40));
        comparison.Columns.Add(CreateColumn("R²", 20));
        comparison.Columns.Add(CreateColumn("Скорр. R²", 21));
        comparison.Columns.Add(CreateColumn("RMSE", 19));
        comparison.Columns[1].ToolTipText = "Доля разброса значений, которую описывает модель.";
        comparison.Columns[2].ToolTipText = "Критерий выбора модели с учётом числа коэффициентов. Чем выше, тем лучше.";
        comparison.Columns[3].ToolTipText = "Среднеквадратическая ошибка на исходных данных в людях.";
        panel.Controls.Add(comparison, 0, 2);
        panel.Controls.Add(selectionNote, 0, 3);
        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildGraph()
    {
        var group = CreateGroup("График", new Padding(12, 0, 0, 0));
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));

        var legend = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        legend.Controls.Add(new Label { Text = "●  Наблюдения", ForeColor = FitPlot.PointColor, AutoSize = true });
        panel.Controls.Add(legend, 0, 0);
        var toggles = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        AddToggle(ModelKind.Linear, "Прямая");
        AddToggle(ModelKind.Quadratic, "Парабола");
        AddToggle(ModelKind.Exponential, "Экспонента");
        panel.Controls.Add(toggles, 0, 1);
        panel.Controls.Add(forecast, 0, 2);
        panel.Controls.Add(plot, 0, 3);

        var tools = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty
        };
        tools.Controls.Add(CreateButton("Весь график", (_, _) => plot.ResetZoom()));
        var zoomOut = CreateButton("−", (_, _) => plot.ChangeZoom(-1));
        zoomOut.AccessibleName = "Отдалить график";
        var zoomIn = CreateButton("+", (_, _) => plot.ChangeZoom(1));
        zoomIn.AccessibleName = "Приблизить график";
        tools.Controls.Add(zoomIn);
        tools.Controls.Add(zoomOut);
        panel.Controls.Add(tools, 0, 4);
        panel.Controls.Add(CreateLabel("Колесо меняет масштаб. Потяните для сдвига.", Color.DimGray), 0, 5);
        group.Controls.Add(panel);
        return group;

        void AddToggle(ModelKind kind, string caption)
        {
            var box = new CheckBox
            {
                Text = caption, ForeColor = FitPlot.ColorFor(kind), AutoSize = true,
                Checked = true, Enabled = false
            };
            box.CheckedChanged += (_, _) => ShowSelectedFit();
            modelVisibility.Add(kind, box);
            toggles.Controls.Add(box);
        }
    }

    private void LoadSample() => LoadData([50000, 68500, 92500, 110000, 132500, 152000, 175000, 195000]);

    private void LoadRandom()
    {
        int[] population = Enumerable.Range(0, 8).Select(_ => Random.Shared.Next(50000, 200001)).ToArray();
        LoadData(population);
    }

    private void LoadData(int[] population)
    {
        updatingInput = true;
        try
        {
            input.CancelEdit();
            input.Rows.Clear();
            for (int i = 0; i < population.Length; i++)
                input.Rows.Add(1946 + 2 * i, population[i]);
        }
        finally
        {
            updatingInput = false;
        }

        Calculate();
    }

    private void ClearInput()
    {
        input.CancelEdit();
        input.Rows.Clear();
        ClearResult();
        status.ForeColor = Color.DimGray;
        status.Text = "Введите данные и нажмите «Рассчитать».";
        input.Focus();
    }

    private void RemoveCurrentRow()
    {
        if (input.EndEdit() && input.CurrentRow is { IsNewRow: false } row)
            input.Rows.RemoveAt(row.Index);
    }

    private void Calculate()
    {
        if (!input.EndEdit())
        {
            ReportError("Завершите редактирование выбранной ячейки.");
            return;
        }

        foreach (DataGridViewRow row in input.Rows)
        {
            if (row.ErrorText.Length == 0)
                continue;
            row.ErrorText = "";
            row.DefaultCellStyle.BackColor = Color.Empty;
            row.DefaultCellStyle.SelectionBackColor = Color.Empty;
        }

        var observations = new List<Observation>();
        var years = new HashSet<int>();
        foreach (DataGridViewRow row in input.Rows)
        {
            if (row.IsNewRow)
                continue;

            string? yearText = row.Cells[0].Value?.ToString();
            string? populationText = row.Cells[1].Value?.ToString();
            if (string.IsNullOrWhiteSpace(yearText) && string.IsNullOrWhiteSpace(populationText))
                continue;

            if (!int.TryParse(yearText, NumberStyles.Integer, Russian, out int year) || year is < 1 or > 9999)
            {
                ReportError("Год должен быть целым числом от 1 до 9999.", row, 0);
                return;
            }

            if (!long.TryParse(populationText, NumberStyles.Integer, Russian, out long population) || population < 0)
            {
                ReportError("Введите целое число ≥ 0.\nПредел — 9 223 372 036 854 775 807.", row, 1);
                return;
            }

            if (!years.Add(year))
            {
                ReportError("Каждый год должен встречаться в таблице один раз.", row, 0);
                return;
            }

            observations.Add(new Observation(year, population));
        }

        if (observations.Count < 2)
        {
            ReportError("Для расчёта нужны хотя бы два наблюдения за разные годы.");
            return;
        }

        Fit[] fits = LeastSquares.FitModels(observations);
        Fit best = LeastSquares.SelectBest(fits);
        ShowResult(observations, fits, best);
    }

    private void ShowResult(IReadOnlyList<Observation> observations, Fit[] fits, Fit best)
    {
        bestFit = best;
        currentFits = fits;
        foreach (var (kind, box) in modelVisibility)
            box.Enabled = fits.Any(fit => fit.Kind == kind);
        comparison.Rows.Clear();
        int bestIndex = 0;
        foreach (Fit fit in fits.OrderBy(fit => fit.Kind))
        {
            int index = comparison.Rows.Add(fit.Name, FormatScore(fit.R2), FormatScore(fit.AdjustedR2),
                fit.Rmse.ToString("N2", Russian));
            DataGridViewRow row = comparison.Rows[index];
            row.Tag = fit;
            if (fit == best)
            {
                bestIndex = index;
                row.DefaultCellStyle.BackColor = PreferredRow;
            }
        }

        plot.SetData(observations, best);
        comparison.CurrentCell = comparison.Rows[bestIndex].Cells[0];
        ShowSelectedFit();
        string bestName = best.Name.ToLower(Russian);
        if (best.AdjustedR2 is double adjusted)
        {
            int ties = fits.Count(fit => Math.Abs(fit.AdjustedR2.GetValueOrDefault() - adjusted) <= 1e-12);
            selectionNote.Text = ties > 1
                ? $"При равном скорр. R² выбрана {bestName} модель."
                : $"По скорр. R² выбрана {bestName} модель.";
            selectionNote.Text += "\nНажмите на строку, чтобы посмотреть её график.";
        }
        else
        {
            selectionNote.Text = best.R2.HasValue
                ? "Две точки задают прямую. Скорр. R² для двух точек не вычисляется."
                : "Число жителей одинаковое во всех строках. R² не определён.";
        }

        status.ForeColor = Color.DimGray;
        status.Text = $"Наблюдений в расчёте: {observations.Count}.";
        if (!modelVisibility[ModelKind.Exponential].Enabled)
            status.Text = observations.Any(point => point.Population == 0)
                ? "Для подбора экспоненты все значения должны быть больше нуля."
                : "Экспоненциальный прогноз выходит за пределы точности расчёта.";
    }

    private void ShowSelectedFit()
    {
        if (bestFit is null || comparison.CurrentRow?.Tag is not Fit selected)
            return;

        string equation = selected.Kind switch
        {
            ModelKind.Linear => "ŷ = a + b·t",
            ModelKind.Quadratic => "ŷ = a + b·t + c·t²",
            ModelKind.Exponential => "ŷ = a·exp(b·t)",
            _ => throw new ArgumentOutOfRangeException(nameof(selected))
        };
        formula.Text = $"{selected.Name} модель   {equation}";
        string values = $"a = {Format(selected.A)}    b = {Format(selected.B)}";
        coefficients.Text = selected.Kind switch
        {
            ModelKind.Quadratic => values + $"\nc = {Format(selected.C!.Value)}    t = x − {selected.FirstYear}",
            _ => values + $"\nt = x − {selected.FirstYear}"
        };

        Fit[] visibleFits = currentFits.Where(fit => modelVisibility[fit.Kind].Checked).ToArray();
        double estimate = selected.ForecastPopulation;
        bool useCompactNumber = Math.Abs(estimate) >= 1e12 || estimate is < 0 and > -1;
        string population = estimate.ToString(useCompactNumber ? "G4" : "N0", Russian);
        forecast.Text = $"◆  Прогноз на {selected.ForecastYear} год — около {population} чел.";
        if (estimate < 0)
            forecast.Text += "\nОтрицательная оценка модели.";
        plot.ShowFit(selected, visibleFits);
    }

    private void ReportError(string message, DataGridViewRow? row = null, int column = 0)
    {
        ClearResult();
        status.ForeColor = Error;
        status.Text = row is null ? message : $"Строка {row.Index + 1}. {message}";
        if (row is null)
            return;

        row.ErrorText = message;
        row.DefaultCellStyle.BackColor = Color.MistyRose;
        row.DefaultCellStyle.SelectionBackColor = Color.MistyRose;
        input.CurrentCell = row.Cells[column];
        input.Focus();
    }

    private void InvalidateResult()
    {
        if (updatingInput || bestFit is null)
            return;

        ClearResult();
        status.ForeColor = Color.DimGray;
        status.Text = "Данные изменены. Нажмите «Рассчитать».";
    }

    private void ClearResult()
    {
        bestFit = null;
        formula.Text = "";
        coefficients.Text = "";
        selectionNote.Text = "";
        currentFits = [];
        foreach (CheckBox box in modelVisibility.Values)
            box.Enabled = false;
        forecast.Text = "";
        comparison.Rows.Clear();
        plot.SetData([], null);
    }

    private static string Format(double number) => number.ToString("G10", Russian);

    private static string FormatScore(double? number) => number?.ToString("F6", Russian) ?? "—";

    private static GroupBox CreateGroup(string title, Padding margin) => new()
    {
        Text = title, Dock = DockStyle.Fill, Margin = margin,
        Padding = new Padding(10, 9, 10, 9)
    };

    private static Label CreateLabel(string text, Color color, bool bold = false, float fontSize = 9.5f) => new()
    {
        Text = text, Dock = DockStyle.Fill, Margin = Padding.Empty,
        ForeColor = color, Font = new Font("Segoe UI", fontSize, bold ? FontStyle.Bold : FontStyle.Regular),
        TextAlign = ContentAlignment.MiddleLeft, UseCompatibleTextRendering = true
    };

    private static Button CreateButton(string text, EventHandler onClick)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += onClick;
        return button;
    }

    private static DataGridView CreateGrid() => new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty,
        BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
        GridColor = Color.FromArgb(217, 225, 234), RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, EnableHeadersVisualStyles = false,
        ColumnHeadersHeight = 28, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        RowTemplate = { Height = 25 },
        ColumnHeadersDefaultCellStyle =
        {
            BackColor = Color.FromArgb(226, 236, 248), ForeColor = Ink,
            SelectionBackColor = Color.FromArgb(226, 236, 248), SelectionForeColor = Ink
        },
        DefaultCellStyle =
        {
            BackColor = Color.White, ForeColor = Ink,
            SelectionBackColor = Color.FromArgb(199, 223, 247), SelectionForeColor = Ink
        }
    };

    private static DataGridViewTextBoxColumn CreateColumn(string title, float weight) => new()
    {
        HeaderText = title, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
        FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable
    };
}
