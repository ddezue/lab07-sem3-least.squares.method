namespace PopulationFit;

internal readonly record struct Observation(int Year, long Population);

internal enum ModelKind
{
    Linear,
    Quadratic,
    Cubic,
    Hyperbolic
}

internal sealed record Fit(
    ModelKind Kind, int FirstYear, int LastYear, int ForecastYear, double A, double B, double? C, double? D,
    double? R2, double? AdjustedR2, double Rmse, Func<double, double> Predict)
{
    public double ForecastPopulation => Predict(ForecastYear);

    public string Name => Kind switch
    {
        ModelKind.Linear => "Линейная",
        ModelKind.Quadratic => "Квадратичная",
        ModelKind.Cubic => "Кубическая",
        ModelKind.Hyperbolic => "Гиперболическая",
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
            FitModel(observations, ModelKind.Linear, lastYear, forecastYear),
            FitModel(observations, ModelKind.Hyperbolic, lastYear, forecastYear)
        ];

        // Для скорректированного R² нужно больше наблюдений, чем коэффициентов.
        if (observations.Count >= 4)
            fits = [.. fits, FitModel(observations, ModelKind.Quadratic, lastYear, forecastYear)];
        if (observations.Count >= 5)
            fits = [.. fits, FitModel(observations, ModelKind.Cubic, lastYear, forecastYear)];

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
        bool hyperbolic = kind == ModelKind.Hyperbolic;
        bool cubic = kind == ModelKind.Cubic;
        bool quadratic = kind is ModelKind.Quadratic or ModelKind.Cubic;

        // Центрируем обратную величину относительно первого года.
        // Разность записана без вычитания близких значений.
        double Basis(double year) => hyperbolic
            ? (firstYear - year) / (firstYear * year)
            : year - firstYear;

        long baseline = observations[0].Population;
        double[] y = observations.Select(point => (double)(point.Population - baseline)).ToArray();
        double[] x = observations.Select(point => Basis(point.Year)).ToArray();
        double meanX = x.Average();
        double meanY = y.Average();
        double[] centeredX = x.Select(value => value - meanX).ToArray();
        double[] centeredY = y.Select(value => value - meanY).ToArray();
        double sumX2 = Dot(centeredX, centeredX);
        double linear = Dot(centeredX, centeredY) / sumX2;

        double meanSquare = 0;
        double squareSlope = 0;
        double c = 0;
        double d = 0;
        double cubeMean = 0;
        double cubeSlope = 0;
        double cubeQuadratic = 0;
        if (quadratic)
        {
            double[] squares = centeredX.Select(value => value * value).ToArray();
            meanSquare = squares.Average();
            squareSlope = Dot(centeredX, squares) / sumX2;
            // Убираем из квадратичного члена проекции на константу и линейный член.
            double[] orthogonal = centeredX.Select((value, i) =>
                squares[i] - meanSquare - squareSlope * value).ToArray();
            c = Dot(orthogonal, centeredY) / Dot(orthogonal, orthogonal);
            if (cubic)
            {
                double[] cubes = centeredX.Select((value, i) => value * squares[i]).ToArray();
                cubeMean = cubes.Average();
                cubeSlope = Dot(centeredX, cubes) / sumX2;
                cubeQuadratic = Dot(orthogonal, cubes) / Dot(orthogonal, orthogonal);
                double[] residual = centeredX.Select((value, i) =>
                    cubes[i] - cubeMean - cubeSlope * value - cubeQuadratic * orthogonal[i]).ToArray();
                d = Dot(residual, centeredY) / Dot(residual, residual);
            }
        }

        double PredictChange(double year)
        {
            double z = Basis(year) - meanX;
            double square = z * z - meanSquare - squareSlope * z;
            return meanY + linear * z + c * square
                + d * (z * z * z - cubeMean - cubeSlope * z - cubeQuadratic * square);
        }

        double centeredQuadratic = c - d * cubeQuadratic;
        double b = linear - d * cubeSlope - centeredQuadratic * (2 * meanX + squareSlope)
            + 3 * d * meanX * meanX;
        double a = baseline + PredictChange(firstYear);
        if (hyperbolic)
            a -= b / firstYear;

        double sse = observations.Select((point, i) => y[i] - PredictChange(point.Year))
            .Sum(error => error * error);
        double sst = Dot(centeredY, centeredY);
        double? r2 = sst > 0 ? 1 - sse / sst : null;
        int degreesOfFreedom = observations.Count - (cubic ? 4 : quadratic ? 3 : 2);
        double? adjusted = degreesOfFreedom > 0 && sst > 0
            ? 1 - (sse / degreesOfFreedom) / (sst / (observations.Count - 1))
            : null;

        return new Fit(kind, firstYear, lastYear, forecastYear, a, b,
            quadratic ? centeredQuadratic - 3 * d * meanX : null, cubic ? d : null, r2, adjusted,
            Math.Sqrt(sse / observations.Count), year => baseline + PredictChange(year));
    }

    private static double Dot(double[] left, double[] right)
    {
        double sum = 0;
        for (int i = 0; i < left.Length; i++)
            sum += left[i] * right[i];
        return sum;
    }
}
