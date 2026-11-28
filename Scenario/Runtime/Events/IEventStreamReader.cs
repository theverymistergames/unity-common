namespace MisterGames.Scenario.Events {
    
    public interface IEventStreamReader<T> {
        void OnReadStream(in T data);
    }
    
}