namespace PopulationFit;

internal readonly record struct Observation(int Year, long Population);

internal enum ModelKind
{
    Linear,
    Quadratic,
    Exponential
}

internal sealed record Fit(
    ModelKind Kind, int FirstYear, int LastYear, int ForecastYear, double A, double B, double? C,
    double? R2, double? AdjustedR2, double Rmse, Func<double, double> Predict)
{
    public double ForecastPopulation => Predict(ForecastYear);

    public string Name => Kind switch
    {
        ModelKind.Linear => "Линейная",
        ModelKind.Quadratic => "Квадратичная",
        ModelKind.Exponential => "Экспоненциальная",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };
}

internal static class LeastSquares
{
    public static Fit[] FitModels(IReadOnlyList<Observation> observations)
    {
        int[] recentYears = observations.Select(point => point.Year).OrderDescending().Take(2).ToArray();
        int lastYear = recentYears[0];
        int forecastYear = lastYear + (lastYear - recentYears[1]);
        Fit[] fits =
        [
            FitModel(observations, ModelKind.Linear, lastYear, forecastYear)
        ];

        if (observations.All(point => point.Population > 0))
        {
            Fit exponential = FitModel(observations, ModelKind.Exponential, lastYear, forecastYear);
            if (exponential.A > 0 && double.IsFinite(exponential.Rmse) && double.IsFinite(exponential.ForecastPopulation))
                fits = [.. fits, exponential];
        }

        // Для скорректированного R² нужно больше наблюдений, чем коэффициентов.
        if (observations.Count >= 4)
            fits = [.. fits, FitModel(observations, ModelKind.Quadratic, lastYear, forecastYear)];
        return fits;
    }

    public static Fit SelectBest(IReadOnlyList<Fit> fits)
    {
        Fit best = fits[0];
        foreach (Fit fit in fits)
        {
            double score = fit.AdjustedR2 ?? fit.R2 ?? 0;
            double bestScore = best.AdjustedR2 ?? best.R2 ?? 0;
            if (score > bestScore + 1e-12)
                best = fit;
        }

        return best;
    }

    private static Fit FitModel(IReadOnlyList<Observation> observations, ModelKind kind, int lastYear, int forecastYear)
    {
        int firstYear = observations.Min(point => point.Year);
        bool exponential = kind == ModelKind.Exponential;
        bool quadratic = kind == ModelKind.Quadratic;

        long baseline = observations[0].Population;
        double[] populationChanges = observations.Select(point => (double)(point.Population - baseline)).ToArray();
        double[] y = exponential
            ? observations.Select(point => Math.Log((double)point.Population / baseline)).ToArray()
            : populationChanges;
        double[] x = observations.Select(point => (double)(point.Year - firstYear)).ToArray();
        double meanX = x.Average();
        double meanY = y.Average();
        double[] centeredX = x.Select(value => value - meanX).ToArray();
        double[] centeredY = y.Select(value => value - meanY).ToArray();
        double sumX2 = Dot(centeredX, centeredX);
        double linear = Dot(centeredX, centeredY) / sumX2;

        double meanSquare = 0;
        double squareSlope = 0;
        double c = 0;
        if (quadratic)
        {
            double[] squares = centeredX.Select(value => value * value).ToArray();
            meanSquare = squares.Average();
            squareSlope = Dot(centeredX, squares) / sumX2;
            // Убираем из квадратичного члена проекции на константу и линейный член.
            double[] orthogonal = centeredX.Select((value, i) =>
                squares[i] - meanSquare - squareSlope * value).ToArray();
            c = Dot(orthogonal, centeredY) / Dot(orthogonal, orthogonal);
        }

        double PredictResponse(double year)
        {
            double z = year - firstYear - meanX;
            return meanY + linear * z + c * (z * z - meanSquare - squareSlope * z);
        }

        double PredictPopulation(double year) => exponential
            ? baseline * Math.Exp(PredictResponse(year))
            : baseline + PredictResponse(year);

        double b = linear - c * (2 * meanX + squareSlope);
        double a = PredictPopulation(firstYear);

        // Сравниваем модели по ошибкам в жителях, включая экспоненту.
        double sse = observations.Select((point, i) => exponential
                ? point.Population - PredictPopulation(point.Year)
                : populationChanges[i] - PredictResponse(point.Year))
            .Sum(error => error * error);
        double populationMean = exponential ? populationChanges.Average() : meanY;
        double sst = populationChanges.Sum(change => (change - populationMean) * (change - populationMean));
        double? r2 = sst > 0 ? 1 - sse / sst : null;
        int degreesOfFreedom = observations.Count - (quadratic ? 3 : 2);
        double? adjusted = degreesOfFreedom > 0 && sst > 0
            ? 1 - (sse / degreesOfFreedom) / (sst / (observations.Count - 1))
            : null;

        return new Fit(kind, firstYear, lastYear, forecastYear, a, b, quadratic ? c : null, r2, adjusted,
            Math.Sqrt(sse / observations.Count), PredictPopulation);
    }

    private static double Dot(double[] left, double[] right)
    {
        double sum = 0;
        for (int i = 0; i < left.Length; i++)
            sum += left[i] * right[i];
        return sum;
    }
}
