namespace RemoteController.WinUi.ViewModels.Pages;

public partial class CommandsViewModel : ObservableObject
{
    public CommandsViewModel()
    {
    }

    public List<int> Numbers { get; } = Enumerable.Range(0, 100).ToList();

    public string NewGroupName
    {
        get;
        set => SetProperty(ref field, value);
    } = "New Group";

    public bool IsNewGroupExpanded
    {
        get;
        set => SetProperty(ref field, value);
    }

    [RelayCommand]
    public void CreateNewGroup()
    {
        //TODO: Create new group.

        //Collapse create control:
        IsNewGroupExpanded = false;
    }
}
