using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>Inspect statically referenced and captured factory types without running a factory or opening storage.</summary>
internal static class RegistrationFactoryTypes
{
    private static readonly Dictionary<short, OpCode> Opcodes = typeof(OpCodes).GetFields()
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(opcode => opcode.Value);

    internal static IEnumerable<Type> For(ServiceDescriptor descriptor)
    {
        Delegate? factory = descriptor.IsKeyedService ? descriptor.KeyedImplementationFactory : descriptor.ImplementationFactory;
        if (factory is null)
        {
            yield break;
        }

        foreach (var member in References(factory.Method).Prepend(factory.Method))
        {
            if (member.DeclaringType is { } owner)
            {
                yield return owner;
            }

            if (member is MethodInfo method)
            {
                yield return method.ReturnType;
                foreach (var argument in method.GetGenericArguments())
                {
                    yield return argument;
                }
            }
        }

        if (factory.Target is not { } target)
        {
            yield break;
        }

        foreach (var field in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            yield return field.FieldType;
            if (field.GetValue(target) is { } captured)
            {
                yield return captured.GetType();
            }
        }
    }

    private static IEnumerable<MemberInfo> References(MethodInfo method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var offset = 0; offset < il.Length;)
        {
            short code = il[offset++];
            if (code == 0xfe)
            {
                code = (short)(0xfe00 | il[offset++]);
            }

            var operand = Opcodes[code].OperandType;
            if (operand is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok
                && Resolve(method, BitConverter.ToInt32(il, offset)) is { } member)
            {
                yield return member;
            }

            offset += OperandSize(operand, il, offset);
        }
    }

    private static int OperandSize(OperandType operand, byte[] il, int offset) => operand switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + BitConverter.ToInt32(il, offset) * 4,
        _ => 4,
    };

    private static MemberInfo? Resolve(
        MethodInfo method,
        int token)
    {
        try
        {
            return method.Module.ResolveMember(token, method.DeclaringType?.GetGenericArguments(), method.GetGenericArguments());
        }
        catch (Exception exception) when (exception is ArgumentException or BadImageFormatException)
        {
            return null;
        }
    }
}
