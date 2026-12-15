using System;
using System.Collections.Generic;
using System.Linq;
using StreamAssist.Shell;

namespace StreamAssist.Components.Data.Model;



// table edits done through DataModel, which can be recorded as undo steps: the ones a person makes in the app (the Data
// tab, a Command Table block) are, given the history; runs and chat never are (no history). A step
// holds the table and row objects themselves (they keep their identity through renames and renumbering): undoing sets
// what was there before the edit and redoing what the edit set, even if a run changed it since, and skips a row or
// table that's gone (or an id that's taken again). Several edits that are one change go in a Group
public sealed class DataEdits(DataModel model, UndoHistory? history)
{
    // private



    private List<IUndoStep>? _group; // the undo steps of the group being made, in the order they were done



    // public api



    public DataModel Model => model;



    // sets a value (typed text or a value, as DataModel.TrySetValue), undone back to every cell it changed
    public bool TrySetValue(string table, int id, string column, object? value)
    {
        if (model.FindTable(table) is not { } found || found.FindRow(id) is not { } row) return model.TrySetValue(table, id, column, value);

        var before = found.Columns.ToDictionary(c => c, c => row.Get(c.Name));
        if (!model.TrySetValue(table, id, column, value)) return false;

        var edited = found.FindColumn(column);
        var changed = before.Where(c => !Equals(c.Value, row.Get(c.Key.Name))).OrderBy(c => c.Key == edited ? 0 : 1) // the edited cell goes back first
            .Select(c => (IUndoStep)new ValueStep(model, found, row, c.Key, c.Value, row.Get(c.Key.Name))).ToList();
        if (changed.Count > 0) Record(changed.Count == 1 ? changed[0] : new UndoSteps(changed));
        return true;
    }



    // a new row with its first values (typed text or values): one refused leaves no row behind
    public bool TryAddRow(string table, out TableRow row, params (string Column, object? Value)[] values)
    {
        if (!model.TryAddRow(table, out row)) return false;

        var id = row.Id;
        if (!values.All(v => model.TrySetValue(table, id, v.Column, v.Value)))
        {
            model.TryDeleteRow(table, id);
            return false;
        }

        Record(new RemoveRowStep(model, model.FindTable(table)!, row));
        return true;
    }



    public bool TryDeleteRow(string table, int id, bool onlyIfEmpty = false)
    {
        var found = model.FindTable(table);
        var row = found?.FindRow(id);
        if (!model.TryDeleteRow(table, id, onlyIfEmpty)) return false;
        if (row != null && !found!.Rows.Contains(row)) Record(new RestoreRowStep(model, found, row)); // onlyIfEmpty may have kept it
        return true;
    }



    // the edits made until it's disposed are one undo step (nested groups join the outer one)
    public IDisposable Group()
    {
        if (_group != null) return new GroupEnd(() => { });

        _group = [];
        return new GroupEnd(() =>
        {
            var steps = _group;
            _group = null;
            steps.Reverse(); // undone last edit first
            if (steps.Count > 0) Record(steps.Count == 1 ? steps[0] : new UndoSteps(steps));
        });
    }



    // helpers



    private void Record(IUndoStep undo)
    {
        if (_group != null) _group.Add(undo);
        else history?.Record(undo);
    }



    private sealed class GroupEnd(Action end) : IDisposable
    {
        private bool _ended;

        public void Dispose()
        {
            if (_ended) return;
            _ended = true;
            end();
        }
    }



    // undo steps



    // sets a cell to Value; its reverse sets it to Other (undoing an edit: Value is from before it, Other what it set)
    private sealed record ValueStep(DataModel Model, TableModel Table, TableRow Row, TableColumn Column, object? Value, object? Other) : IUndoStep
    {
        public IUndoStep? Apply()
        {
            if (!Model.Tables.Contains(Table) || !Table.Rows.Contains(Row) || !Table.Columns.Contains(Column)) return null;

            var reverse = this with { Value = Other, Other = Value };
            if (Equals(Row.Get(Column.Name), Value)) return reverse;
            return Model.TrySetValue(Table.Name, Row.Id, Column.Name, Value) ? reverse : null;
        }
    }



    // takes an added row away again
    private sealed record RemoveRowStep(DataModel Model, TableModel Table, TableRow Row) : IUndoStep
    {
        public IUndoStep? Apply()
        {
            if (!Model.Tables.Contains(Table) || !Table.Rows.Contains(Row)) return null;
            return Model.TryDeleteRow(Table.Name, Row.Id) ? new RestoreRowStep(Model, Table, Row) : null;
        }
    }



    // puts a deleted row back with its id and values
    private sealed record RestoreRowStep(DataModel Model, TableModel Table, TableRow Row) : IUndoStep
    {
        public IUndoStep? Apply()
        {
            if (!Model.Tables.Contains(Table) || Table.FindRow(Row.Id) != null) return null;
            return Model.TryRestoreRow(Table, Row) ? new RemoveRowStep(Model, Table, Row) : null;
        }
    }
}
