using System;
using System.Collections.Generic;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Core.Persistence;
using StreamAssist.Components.Input.Model;

namespace StreamAssist.Components.Input.Background;



public class InputSaveManager : IDisposable
{
    public const string FileName = "input"; // Config/input.json

    // private



    private readonly InputComponentModel _model;
    private readonly DelayedSave _save; // a burst of changes (a slider dragged, keys bound) is saved once



    // constructor



    public InputSaveManager(InputComponentModel model)
    {
        _model = model;
        _save = new(() => JsonFileStore.Save(FileName, _model), TimeSpan.FromSeconds(1));

        SubscribeToComponentModel(_model);
    }



    // model callbacks



    // anything in a config (its boxes, their settings, keys and bindings), another config picked, added or deleted
    private void OnConfigsChanged() => Save();



    // public api



    public void Save() => _save.Request();



    // helpers



    private void SubscribeToComponentModel(InputComponentModel component)
    {
        SubscribeToListModel(component.ListModel);
    }



    private void UnsubscribeFromComponentModel(InputComponentModel component)
    {
        UnsubscribeFromListModel(component.ListModel);
    }



    private void SubscribeToListModel(InputListModel list) => list.Changed += OnConfigsChanged;



    private void UnsubscribeFromListModel(InputListModel list) => list.Changed -= OnConfigsChanged;



    // disposal



    // a save still waiting (the last second's changes) is written now, not dropped (DelayedSave)
    public void Dispose()
    {
        UnsubscribeFromComponentModel(_model);

        _save.Dispose();
    }
}