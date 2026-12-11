namespace AvaloniaVisualBasic.Runtime.Interpreter;

public class ModuleExecutionContext
{
    private ExecutionState state = new();

    public ExecutionState State => state;

    // VB7 M6 phase 2: class definitions shared by the interpreters of one
    // run (see VBClassRegistry). A class module registers itself here
    // when constructed; modules that use the class resolve it here.
    public VBClassRegistry ClassRegistry { get; } = new();

    public bool TryUpdateVariable(ExecutionEnvironment env, string name, Vb6Value value)
    {
        if (env.TryGetVariableLocation(name, out var loc))
        {
            state[loc] = value;
            return true;
        }

        return false;
    }

    public bool TryGetVariable(ExecutionEnvironment env, string name, out Vb6Value value)
    {
        if (env.TryGetVariableLocation(name, out var loc))
        {
            value = state[loc];
            return true;
        }
        value = default;
        return false;
    }

    public void AllocVariable(ExecutionEnvironment env, string name, Vb6Value value)
    {
        var loc = state.Alloc(value);
        env.DefineVariable(name, loc);
    }
}