using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using UAlbion.Api.Eventing;

namespace UAlbion.Tests;

/// <summary>
/// Finds out which events the components of the game subscribe to by reading their compiled code, and whether the
/// handlers do anything apart from writing to the log or returning a constant.
/// </summary>
static class HandlerScanner
{
    static readonly HashSet<string> SubscribeMethods = ["On", "OnAsync", "OnQuery", "OnQueryAsync", "OnDirectCall", "After", "AfterAsync"];
    static readonly HashSet<string> LogMethods = ["Verbose", "Info", "Warn", "Error", "Critical"];
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(x => (OpCode)x.GetValue(null))
        .ToDictionary(x => x.Value);

    /// <summary>All handlers by the type of event</summary>
    public static ILookup<Type, MethodBase> FindHandlers(params Assembly[] assemblies)
    {
        var handlers = new List<(Type Event, MethodBase Handler)>();
        var methods = assemblies
            .SelectMany(x => x.GetTypes())
            .SelectMany(x => x.GetMethods(All).Cast<MethodBase>().Concat(x.GetConstructors(All)));

        foreach (var method in methods)
        {
            MethodBase target = null;
            foreach (var (_, operand) in Read(method))
            {
                if (operand is not MethodBase called)
                    continue;

                if (called is MethodInfo { IsGenericMethod: true } info
                    && SubscribeMethods.Contains(info.Name)
                    && typeof(Component).IsAssignableFrom(info.DeclaringType))
                {
                    var type = info.GetGenericArguments()[0];
                    if (!type.IsGenericParameter && target != null)
                        handlers.Add((type, target));
                    target = null;
                }
                else if (called.Name != ".ctor") // The last method that was turned into a delegate
                {
                    target = called;
                }
            }
        }

        return handlers.ToLookup(x => x.Event, x => x.Handler);
    }

    public static bool DoesSomething(MethodBase handler)
    {
        // The code of async methods is somewhere else
        if (handler.GetCustomAttribute<AsyncStateMachineAttribute>() is { } stateMachine)
            handler = stateMachine.StateMachineType.GetMethod("MoveNext", All);

        foreach (var (code, operand) in Read(handler))
        {
            switch (operand)
            {
                case FieldInfo field when code.Name.StartsWith("st", StringComparison.Ordinal) && !field.Name.StartsWith('<'):
                    return true;

                case MethodBase called:
                    if (LogMethods.Contains(called.Name) && typeof(Component).IsAssignableFrom(called.DeclaringType))
                        continue;

                    if (called.DeclaringType?.Namespace is { } ns && (ns.StartsWith("System", StringComparison.Ordinal) && called.DeclaringType != typeof(Action)))
                        continue;

                    if (called.DeclaringType is { } type && (type.Name.StartsWith("AlbionTask", StringComparison.Ordinal)))
                        continue;

                    return true;
            }
        }

        return false;
    }

    static IEnumerable<(OpCode Code, object Operand)> Read(MethodBase method)
    {
        var il = method?.GetMethodBody()?.GetILAsByteArray();
        if (il == null)
            yield break;

        var typeArgs = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int i = 0; i < il.Length;)
        {
            short value = il[i++];
            if (value == 0xfe)
                value = (short)(0xfe00 | il[i++]);

            var code = OpCodesByValue[value];
            object operand = null;
            switch (code.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: i++; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: i += 8; break;
                case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineTok:
                    operand = method.Module.ResolveMember(BitConverter.ToInt32(il, i), typeArgs, methodArgs);
                    i += 4;
                    break;
                default: i += 4; break;
            }

            yield return (code, operand);
        }
    }
}
