using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using FluentASM_IDE.Models;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace FluentASM_IDE.Services;

/// <summary>
/// Construye la geometría de los iconos vectoriales del IDE.
/// <para>
/// WinUI 3 no admite que dos elementos compartan la misma instancia de
/// <see cref="Geometry"/>: el segundo deja de dibujarse. Por eso cada
/// elemento crea la suya a partir del trazo oficial del catálogo.
/// </para>
/// <para>
/// El trazo se interpreta sobre la retícula de 20 × 20 unidades en la que
/// Microsoft diseñó los iconos y se entrega ya escalado al tamaño en DIP que
/// ocupa el icono. Así el dibujo no depende de la fuente instalada ni de si
/// la aplicación va empaquetada o no.
/// </para>
/// </summary>
public static class FluentIconGeometry
{
    /// <summary>Lado de la retícula oficial de los iconos, en unidades SVG.</summary>
    public const double DesignSize = 20d;

    private static readonly ConcurrentDictionary<FluentIconKind, ParsedIcon> ParsedIcons = new();

    /// <summary>
    /// Crea una geometría nueva para el icono indicado, escalada al tamaño
    /// indicado.
    /// </summary>
    /// <param name="kind">Icono que se quiere dibujar.</param>
    /// <param name="size">Lado del icono, en DIP.</param>
    /// <returns>Una geometría exclusiva del elemento que la usa.</returns>
    public static Geometry Create(FluentIconKind kind, double size)
    {
        if (kind == FluentIconKind.None)
        {
            return new PathGeometry { FillRule = FillRule.Nonzero };
        }

        ParsedIcon icon = GetParsedIcon(kind);
        return icon.CreateGeometry(size / DesignSize);
    }

    private static ParsedIcon GetParsedIcon(FluentIconKind kind)
        => ParsedIcons.GetOrAdd(kind, static value => ParsedIcon.Parse(FluentIcon.GetPathData(value)));

    /// <summary>
    /// Trazo ya interpretado: una lista de figuras con sus segmentos. Es solo
    /// datos, así que puede compartirse; la geometría que se entrega a cada
    /// elemento se construye aparte.
    /// </summary>
    private sealed class ParsedIcon
    {
        private readonly List<ParsedFigure> _figures;

        private ParsedIcon(List<ParsedFigure> figures)
        {
            _figures = figures;
        }

        /// <summary>
        /// Interpreta un trazo SVG con la gramática de «M», «L», «H», «V»,
        /// «C» y «Z» en coordenadas absolutas, que es la que usan los iconos
        /// oficiales de Fluent UI System Icons.
        /// </summary>
        /// <param name="pathData">Trazo del icono.</param>
        /// <returns>El trazo interpretado.</returns>
        public static ParsedIcon Parse(string pathData)
        {
            if (string.IsNullOrEmpty(pathData))
            {
                throw new FormatException("El icono no tiene trazo vectorial.");
            }

            List<ParsedFigure> figures = new();
            int index = 0;
            Point current = default;
            Point start = default;
            ParsedFigure? figure = null;

            while (index < pathData.Length)
            {
                SkipSeparators(pathData, ref index);
                if (index >= pathData.Length)
                {
                    break;
                }

                char command = pathData[index];
                index++;

                switch (command)
                {
                    case 'M':
                        current = ReadPoint(pathData, ref index);
                        start = current;
                        figure = new ParsedFigure(current);
                        figures.Add(figure);

                        // Los pares de coordenadas que siguen a un «M» son líneas.
                        while (TryReadPoint(pathData, ref index, out Point point))
                        {
                            figure.AddLine(point);
                            current = point;
                        }

                        break;

                    case 'L':
                    {
                        ParsedFigure target = RequireFigure(figure);
                        while (TryReadPoint(pathData, ref index, out Point point))
                        {
                            target.AddLine(point);
                            current = point;
                        }

                        break;
                    }

                    case 'H':
                    {
                        ParsedFigure target = RequireFigure(figure);
                        while (TryReadNumber(pathData, ref index, out double x))
                        {
                            Point point = new(x, current.Y);
                            target.AddLine(point);
                            current = point;
                        }

                        break;
                    }

                    case 'V':
                    {
                        ParsedFigure target = RequireFigure(figure);
                        while (TryReadNumber(pathData, ref index, out double y))
                        {
                            Point point = new(current.X, y);
                            target.AddLine(point);
                            current = point;
                        }

                        break;
                    }

                    case 'C':
                    {
                        ParsedFigure target = RequireFigure(figure);
                        while (TryReadPoint(pathData, ref index, out Point control1)
                            && TryReadPoint(pathData, ref index, out Point control2)
                            && TryReadPoint(pathData, ref index, out Point endPoint))
                        {
                            target.AddCubic(control1, control2, endPoint);
                            current = endPoint;
                        }

                        break;
                    }

                    case 'Z':
                    {
                        ParsedFigure target = RequireFigure(figure);
                        target.Close();
                        current = start;
                        break;
                    }

                    default:
                        throw new FormatException($"Comando «{command}» no admitido en el trazo del icono.");
                }
            }

            return new ParsedIcon(figures);
        }

        /// <summary>
        /// Construye una geometría nueva a partir del trazo interpretado,
        /// escalada por el factor indicado.
        /// </summary>
        /// <param name="scale">Factor de escala respecto de la retícula oficial.</param>
        /// <returns>Una geometría exclusiva del elemento que la usa.</returns>
        public Geometry CreateGeometry(double scale)
        {
            var geometry = new PathGeometry { FillRule = FillRule.Nonzero };

            foreach (ParsedFigure figure in _figures)
            {
                var pathFigure = new PathFigure
                {
                    StartPoint = Scale(figure.StartPoint, scale),
                    IsClosed = figure.IsClosed,
                };

                foreach (ParsedSegment segment in figure.Segments)
                {
                    pathFigure.Segments.Add(segment.Create(scale));
                }

                geometry.Figures.Add(pathFigure);
            }

            return geometry;
        }

        private static Point Scale(Point point, double scale)
            => new(point.X * scale, point.Y * scale);

        private static ParsedFigure RequireFigure(ParsedFigure? figure)
            => figure ?? throw new FormatException("El trazo del icono debe empezar con un comando «M».");

        private static void SkipSeparators(string pathData, ref int index)
        {
            while (index < pathData.Length)
            {
                char current = pathData[index];
                if (current != ' ' && current != ',' && current != '\t' && current != '\r' && current != '\n')
                {
                    break;
                }

                index++;
            }
        }

        private static bool IsNumberChar(char value)
            => char.IsDigit(value) || value == '.' || value == '-' || value == '+' || value == 'e' || value == 'E';

        private static bool TryReadNumber(string pathData, ref int index, out double value)
        {
            SkipSeparators(pathData, ref index);

            int start = index;
            while (index < pathData.Length && IsNumberChar(pathData[index]))
            {
                index++;
            }

            if (index == start)
            {
                value = 0d;
                return false;
            }

            value = double.Parse(pathData.AsSpan(start, index - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            return true;
        }

        private static double ReadNumber(string pathData, ref int index)
        {
            if (!TryReadNumber(pathData, ref index, out double value))
            {
                throw new FormatException($"El trazo del icono se ha interrumpido en la posición {index}.");
            }

            return value;
        }

        private static bool TryReadPoint(string pathData, ref int index, out Point point)
        {
            SkipSeparators(pathData, ref index);

            if (index >= pathData.Length || !IsNumberChar(pathData[index]))
            {
                point = default;
                return false;
            }

            double x = ReadNumber(pathData, ref index);
            double y = ReadNumber(pathData, ref index);
            point = new Point(x, y);
            return true;
        }

        private static Point ReadPoint(string pathData, ref int index)
        {
            if (!TryReadPoint(pathData, ref index, out Point point))
            {
                throw new FormatException($"El trazo del icono se ha interrumpido en la posición {index}.");
            }

            return point;
        }
    }

    /// <summary>Figura cerrada o abierta del trazo.</summary>
    private sealed class ParsedFigure
    {
        private readonly List<ParsedSegment> _segments = new();

        public ParsedFigure(Point startPoint) => StartPoint = startPoint;

        public Point StartPoint { get; }

        public bool IsClosed { get; private set; }

        public IReadOnlyList<ParsedSegment> Segments => _segments;

        public void AddLine(Point endPoint) => _segments.Add(new ParsedLineSegment(endPoint));

        public void AddCubic(Point control1, Point control2, Point endPoint)
            => _segments.Add(new ParsedCubicSegment(control1, control2, endPoint));

        public void Close() => IsClosed = true;
    }

    /// <summary>Segmento del trazo, capaz de crear su equivalente de WinUI.</summary>
    private abstract class ParsedSegment
    {
        public abstract PathSegment Create(double scale);
    }

    /// <summary>Línea recta.</summary>
    private sealed class ParsedLineSegment : ParsedSegment
    {
        public ParsedLineSegment(Point endPoint) => EndPoint = endPoint;

        public Point EndPoint { get; }

        public override PathSegment Create(double scale)
            => new LineSegment { Point = new Point(EndPoint.X * scale, EndPoint.Y * scale) };
    }

    /// <summary>Curva cúbica de Bézier.</summary>
    private sealed class ParsedCubicSegment : ParsedSegment
    {
        public ParsedCubicSegment(Point control1, Point control2, Point endPoint)
        {
            Control1 = control1;
            Control2 = control2;
            EndPoint = endPoint;
        }

        public Point Control1 { get; }

        public Point Control2 { get; }

        public Point EndPoint { get; }

        public override PathSegment Create(double scale)
            => new BezierSegment
            {
                Point1 = new Point(Control1.X * scale, Control1.Y * scale),
                Point2 = new Point(Control2.X * scale, Control2.Y * scale),
                Point3 = new Point(EndPoint.X * scale, EndPoint.Y * scale),
            };
    }
}
