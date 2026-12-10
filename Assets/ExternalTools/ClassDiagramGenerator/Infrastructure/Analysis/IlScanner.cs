using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    /// <summary>
    /// Lists the methods and fields a compiled method body uses, by reading its IL.
    /// This is what makes call links exact: "enemy.Init()" links to the Enemy type only, never to every type with an Init method.
    /// </summary>
    public static class IlScanner
    {
        private static readonly OpCode[] OneByteOpCodes = new OpCode[0x100];
        private static readonly OpCode[] TwoByteOpCodes = new OpCode[0x100];

        static IlScanner()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!(field.GetValue(null) is OpCode opCode))
                    continue;

                ushort value = unchecked((ushort)opCode.Value);
                if (opCode.Size == 1)
                    OneByteOpCodes[value] = opCode;
                else
                    TwoByteOpCodes[value & 0xFF] = opCode;
            }
        }

        public static List<MemberInfo> ReferencedMembers(MethodBase method)
        {
            var result = new List<MemberInfo>();
            byte[] il;

            try
            {
                il = method.GetMethodBody()?.GetILAsByteArray();
            }
            catch (Exception)
            {
                return result;
            }

            if (il == null || il.Length == 0)
                return result;

            var module = method.Module;
            var declaringType = method.DeclaringType;
            Type[] typeArguments = declaringType != null && declaringType.IsGenericType ? declaringType.GetGenericArguments() : null;
            Type[] methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;

            int position = 0;
            while (position < il.Length)
            {
                OpCode opCode;
                byte code = il[position++];

                if (code == 0xFE)
                {
                    if (position >= il.Length)
                        break;
                    opCode = TwoByteOpCodes[il[position++]];
                }
                else
                {
                    opCode = OneByteOpCodes[code];
                }

                if (opCode.Size == 0)
                    break; // Unknown byte: stop rather than read garbage.

                int operandSize = OperandSize(opCode.OperandType, il, position);
                if (position + operandSize > il.Length)
                    break;

                if (opCode.OperandType == OperandType.InlineMethod || opCode.OperandType == OperandType.InlineField)
                {
                    int token = BitConverter.ToInt32(il, position);
                    try
                    {
                        MemberInfo member = opCode.OperandType == OperandType.InlineMethod
                            ? module.ResolveMethod(token, typeArguments, methodArguments)
                            : module.ResolveField(token, typeArguments, methodArguments);

                        if (member != null)
                            result.Add(member);
                    }
                    catch (Exception)
                    {
                        // A member from an assembly that is not loaded, or a generic context we cannot rebuild: not a link we can prove.
                    }
                }

                position += operandSize;
            }

            return result;
        }

        private static int OperandSize(OperandType operandType, byte[] il, int position)
        {
            switch (operandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    return position + 4 <= il.Length ? 4 + 4 * BitConverter.ToInt32(il, position) : il.Length;
                default:
                    return 4;
            }
        }
    }
}
