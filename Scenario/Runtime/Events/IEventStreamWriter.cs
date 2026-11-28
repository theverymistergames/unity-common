namespace MisterGames.Scenario.Events {
    
    public interface IEventStreamWriter<T> {
        void OnWriteStream(ref T data);
    }
    
}