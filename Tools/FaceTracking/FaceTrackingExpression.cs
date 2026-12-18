// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Vinyl.FaceTracking
{
    // A bounded parser, never C# evaluation. Compile once per descriptor change.
    internal sealed class FaceTrackingExpression
    {
        internal const int AvatarInstructionBudget = 2048;
        private readonly Node root;
        internal int InstructionCount => root.Instructions;

        private FaceTrackingExpression(Node root)
        {
            this.root = root;
        }

        internal float Evaluate(float[] inputs) => root.Evaluate(inputs);

        internal static FaceTrackingExpression Compile(string expression, Func<string, int> resolveInput)
        {
            var parser = new Parser(expression, resolveInput);
            return new FaceTrackingExpression(parser.Parse());
        }

        private sealed class Node
        {
            internal string Op;
            internal float Value;
            internal int Input = -1;
            internal Node[] Args = Array.Empty<Node>();
            internal bool IsConstant => Op == null && Input < 0;
            internal int Instructions
            {
                get
                {
                    int count = 1;
                    foreach (Node arg in Args)
                    {
                        count += arg.Instructions;
                    }

                    return count;
                }
            }

            internal float Evaluate(float[] inputs)
            {
                if (Op == null)
                {
                    return Input < 0 ? Value : inputs[Input];
                }

                float a = Args[0].Evaluate(inputs);
                if (Op == "neg")
                {
                    return -a;
                }

                if (Op == "abs")
                {
                    return Math.Abs(a);
                }

                float b = Args[1].Evaluate(inputs);
                switch (Op)
                {
                    case "+":
                        return a + b;
                    case "-":
                        return a - b;
                    case "*":
                        return a * b;
                    case "/":
                        return b == 0f ? 0f : a / b;
                    case "min":
                        return Math.Min(a, b);
                    case "max":
                        return Math.Max(a, b);
                    case "clamp":
                        return Math.Min(Math.Max(a, b), Args[2].Evaluate(inputs));
                    default:
                        throw new InvalidOperationException("Unknown expression operator.");
                }
            }
        }

        private sealed class Parser
        {
            private readonly string source;
            private readonly Func<string, int> resolveInput;
            private int position;
            private int tokens;
            private int instructions;
            private int nesting;

            internal Parser(string source, Func<string, int> resolveInput)
            {
                if (string.IsNullOrWhiteSpace(source))
                {
                    throw new FormatException("Expression is empty.");
                }

                if (source.Length > 1024)
                {
                    throw new FormatException("Expression exceeds 1024 characters.");
                }

                this.source = source;
                this.resolveInput = resolveInput;
            }

            internal Node Parse()
            {
                Node result = Sum();
                Space();
                if (position != source.Length)
                {
                    throw Error("Unexpected character");
                }

                if (StackDepth(result) > 32)
                {
                    throw Error("Evaluation stack exceeds 32 values");
                }

                return result;
            }

            private static int StackDepth(Node node)
            {
                int depth = 1;
                for (int i = 0; i < node.Args.Length; i++)
                {
                    depth = Math.Max(depth, i + StackDepth(node.Args[i]));
                }

                return depth;
            }

            private Node Sum()
            {
                Node left = Product();
                while (true)
                {
                    if (TryTake('+'))
                    {
                        left = Operation("+", left, Product());
                    }
                    else if (TryTake('-'))
                    {
                        left = Operation("-", left, Product());
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private Node Product()
            {
                Node left = Operand();
                while (true)
                {
                    if (TryTake('*'))
                    {
                        left = Operation("*", left, Operand());
                    }
                    else if (TryTake('/'))
                    {
                        left = Operation("/", left, Operand());
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private Node Operand()
            {
                if (++nesting > 32)
                {
                    throw Error("Expression nests more than 32 levels");
                }

                try
                {
                    if (TryTake('-'))
                    {
                        return Operation("neg", Operand());
                    }

                    if (TryTake('('))
                    {
                        Node inner = Sum();
                        Require(')');
                        return inner;
                    }
                    Space();
                    int start = position;
                    if (position < source.Length && (char.IsDigit(source[position]) || source[position] == '.'))
                    {
                        while (position < source.Length && (char.IsDigit(source[position]) || source[position] == '.'))
                        {
                            position++;
                        }

                        if (position < source.Length && (source[position] == 'e' || source[position] == 'E'))
                        {
                            position++;
                            if (position < source.Length && (source[position] == '+' || source[position] == '-'))
                            {
                                position++;
                            }

                            while (position < source.Length && char.IsDigit(source[position]))
                            {
                                position++;
                            }
                        }
                        string literal = source.Substring(start, position - start);
                        Token();
                        if (literal.Length > 20 || !float.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                            || float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) > 10000f)
                        {
                            throw Error("Invalid numeric literal (maximum magnitude is 10000)");
                        }

                        Instruction();
                        return new Node { Value = value };
                    }
                    if (position < source.Length && (char.IsLetter(source[position]) || source[position] == '_'))
                    {
                        position++;
                        while (position < source.Length && (char.IsLetterOrDigit(source[position]) || source[position] == '_'))
                        {
                            position++;
                        }

                        string name = source.Substring(start, position - start);
                        Token();
                        if (TryTake('('))
                        {
                            int arity = name == "abs" ? 1 : name == "min" || name == "max" ? 2 : name == "clamp" ? 3 : 0;
                            if (arity == 0)
                            {
                                throw Error("Unknown function '" + name + "'");
                            }

                            var args = new Node[arity];
                            for (int i = 0; i < arity; i++)
                            {
                                if (i > 0)
                                {
                                    Require(',');
                                }

                                args[i] = Sum();
                            }
                            Require(')');
                            return Operation(name, args);
                        }
                        int input = resolveInput(name);
                        if (input < 0)
                        {
                            throw Error("Unknown or disabled input '" + name + "'");
                        }

                        Instruction();
                        return new Node { Input = input };
                    }
                    throw Error("Expected a number, input, function, or parenthesis");
                }
                finally { nesting--; }
            }

            private Node Operation(string op, params Node[] args)
            {
                Instruction();
                var node = new Node { Op = op, Args = args };
                bool bIsConstant = true;
                foreach (Node arg in args)
                {
                    bIsConstant &= arg.IsConstant;
                }

                return bIsConstant ? new Node { Value = node.Evaluate(null) } : node;
            }

            private void Instruction()
            {
                if (++instructions > 256)
                {
                    throw Error("Expression exceeds 256 instructions before simplification");
                }
            }

            private void Token()
            {
                if (++tokens > 256)
                {
                    throw Error("Expression exceeds 256 tokens");
                }
            }

            private void Space()
            {
                while (position < source.Length && char.IsWhiteSpace(source[position]))
                {
                    position++;
                }
            }

            private bool TryTake(char character)
            {
                Space();
                if (position == source.Length || source[position] != character)
                {
                    return false;
                }

                position++;
                Token();
                return true;
            }

            private void Require(char character)
            {
                if (!TryTake(character))
                {
                    throw Error("Expected '" + character + "'");
                }
            }

            private FormatException Error(string message) => new FormatException(message + " at character " + (position + 1) + ".");
        }
    }
}
#endif
