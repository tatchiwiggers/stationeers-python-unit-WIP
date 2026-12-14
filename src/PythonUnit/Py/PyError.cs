using System;

namespace PythonUnit.Py
{
    /// <summary>A syntax or runtime error in a Python-unit script. Line is 1-based.</summary>
    public class PyError : Exception
    {
        public int Line { get; }

        public PyError(string message, int line) : base(message)
        {
            Line = line;
        }

        public override string ToString() => $"line {Line}: {Message}";
    }
}
