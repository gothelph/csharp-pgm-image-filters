using System.Globalization;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0 || args[0] is "--help" or "-h")
{
    Console.WriteLine("dotnet run -- invert|threshold|blur input.pgm output.pgm [значение]");
    return args.Length == 0 ? 2 : 0;
}

try
{
    if (args.Length is < 3 or > 4)
        throw new FormatException("Укажите фильтр, входной и выходной файлы.");

    var image = PgmImage.Read(args[1]);
    var result = args[0] switch
    {
        "invert" when args.Length == 3 => image.Map(pixel => image.Maximum - pixel),
        "threshold" when args.Length == 4 => Threshold(image, ReadInteger(args[3])),
        "blur" when args.Length == 4 => image.Blur(ReadInteger(args[3])),
        _ => throw new FormatException("Проверьте название фильтра и его параметры.")
    };
    result.SaveNew(args[2]);
    Console.WriteLine($"Сохранено изображение {result.Width} × {result.Height}.");
    return 0;
}
catch (Exception error) when (error is ArgumentException or FormatException or IOException
                              or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Ошибка изображения: {error.Message}");
    return 1;
}

static int ReadInteger(string value) => int.TryParse(value, NumberStyles.None,
                                                      CultureInfo.InvariantCulture, out var result)
    ? result
    : throw new FormatException("Параметр фильтра должен быть целым неотрицательным числом.");

static PgmImage Threshold(PgmImage image, int cutoff)
{
    if (cutoff > image.Maximum)
        throw new FormatException($"Порог должен быть от 0 до {image.Maximum}.");
    return image.Map(pixel => pixel >= cutoff ? image.Maximum : 0);
}

sealed record PgmImage(int Width, int Height, int Maximum, int[] Pixels)
{
    public static PgmImage Read(string path)
    {
        using var input = Tokens(path).GetEnumerator();
        if (!input.MoveNext() || input.Current != "P2")
            throw new FormatException("Ожидается текстовое изображение PGM с заголовком P2.");

        var width = ReadNumber(input, "ширина");
        var height = ReadNumber(input, "высота");
        var maximum = ReadNumber(input, "максимальная яркость");
        if (width < 1 || height < 1 || (long)width * height > 1_000_000)
            throw new FormatException("Поддерживаются непустые изображения до 1 000 000 пикселей.");
        if (maximum is < 1 or > 65535)
            throw new FormatException("Максимальная яркость должна быть от 1 до 65535.");

        var pixels = new int[width * height];
        for (var index = 0; index < pixels.Length; index++)
        {
            var pixel = ReadNumber(input, $"пиксель {index + 1}");
            if (pixel > maximum)
                throw new FormatException($"Яркость пикселя {index + 1} превышает максимум.");
            pixels[index] = pixel;
        }
        if (input.MoveNext())
            throw new FormatException("В файле больше пикселей, чем указано в заголовке.");
        return new PgmImage(width, height, maximum, pixels);
    }

    public PgmImage Map(Func<int, int> transform) =>
        this with { Pixels = Pixels.Select(transform).ToArray() };

    public PgmImage Blur(int radius)
    {
        if (radius is < 1 or > 50)
            throw new FormatException("Радиус размытия должен быть от 1 до 50.");
        var stride = Width + 1;
        var sums = new long[stride * (Height + 1)];
        for (var row = 0; row < Height; row++)
        {
            long rowSum = 0;
            for (var column = 0; column < Width; column++)
            {
                rowSum += Pixels[row * Width + column];
                sums[(row + 1) * stride + column + 1] = sums[row * stride + column + 1] + rowSum;
            }
        }

        var result = new int[Pixels.Length];
        for (var row = 0; row < Height; row++)
        for (var column = 0; column < Width; column++)
        {
            var top = Math.Max(0, row - radius);
            var bottom = Math.Min(Height, row + radius + 1);
            var left = Math.Max(0, column - radius);
            var right = Math.Min(Width, column + radius + 1);
            var sum = sums[bottom * stride + right] - sums[top * stride + right]
                    - sums[bottom * stride + left] + sums[top * stride + left];
            var area = (bottom - top) * (right - left);
            result[row * Width + column] = (int)((sum + area / 2) / area);
        }
        return this with { Pixels = result };
    }

    public void SaveNew(string path)
    {
        var destination = Path.GetFullPath(path);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                created = true;
                using var writer = new StreamWriter(stream, Encoding.ASCII);
                writer.WriteLine("P2");
                writer.WriteLine(FormattableString.Invariant($"{Width} {Height}"));
                writer.WriteLine(Maximum.ToString(CultureInfo.InvariantCulture));
                foreach (var block in Pixels.Chunk(12))
                    writer.WriteLine(string.Join(" ", block.Select(pixel =>
                        pixel.ToString(CultureInfo.InvariantCulture))));
            }
            File.Move(temporary, destination);
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    private static int ReadNumber(IEnumerator<string> input, string label) =>
        input.MoveNext() && int.TryParse(input.Current, NumberStyles.None,
                                         CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"Ожидается число: {label}.");

    private static IEnumerable<string> Tokens(string path)
    {
        foreach (var line in File.ReadLines(path))
        {
            var comment = line.IndexOf('#');
            var data = comment < 0 ? line : line[..comment];
            foreach (var token in data.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                yield return token;
        }
    }
}
