using System;
using System.Collections.Generic;

namespace Spacefarer.Harness
{
    /// <summary>Tiny assertion runner: every failed check is printed and counted; the exit code is the count.</summary>
    public static class Check
    {
        public static int Failures;
        public static int Passes;
        private static string s_section = string.Empty;

        public static void Section(string name)
        {
            s_section = name;
        }

        public static void That(bool condition, string what)
        {
            if (condition)
            {
                Passes++;
                return;
            }

            Failures++;
            Console.WriteLine("FAIL [" + s_section + "] " + what);
        }

        /// <summary>Records whether <paramref name="value"/> is set, and returns it, so a check can guard the next ones.</summary>
        public static bool NotNull(object value, string what)
        {
            That(value != null, what + " exists");
            return value != null;
        }

        public static void Equal<T>(T expected, T actual, string what)
        {
            That(EqualityComparer<T>.Default.Equals(expected, actual), what + " (expected <" + expected + ">, got <" + actual + ">)");
        }

        public static void Near(float expected, float actual, float tolerance, string what)
        {
            That(Math.Abs(expected - actual) <= tolerance, what + " (expected " + expected + ", got " + actual + ")");
        }
    }
}
