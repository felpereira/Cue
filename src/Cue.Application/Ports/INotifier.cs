namespace Cue.Application.Ports;

public interface INotifier
{
    void Notify(string title, string message);

    void NotifyQuestions(IReadOnlyList<string> questions);
}
