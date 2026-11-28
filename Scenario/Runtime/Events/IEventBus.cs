using System;
using System.Collections.Generic;

namespace MisterGames.Scenario.Events {

    public interface IEventBus : IDisposable {

        event Action<EventReference> OnAnyEventRaised;

        Dictionary<EventReference, int> RaisedEvents { get; }
        
        bool IsRaisedAtLeastOnce(EventReference e);
        int GetCount(EventReference e);
        
        void Raise(EventReference e, int add = 1);
        void SetCount(EventReference e, int count);
        
        void Publish<T>(EventReference e, T data);
        void PublishGlobal<T>(T data);

        void AddStreamGlobal<T>(IEventStreamWriter<T> streamWriter);
        void RemoveStreamGlobal<T>(IEventStreamWriter<T> streamWriter);
        void RequestStreamGlobal<T>(T defaultValue = default);
        T ReadStreamGlobal<T>(T defaultValue = default);

        void AddStream<T>(EventReference e, IEventStreamWriter<T> streamWriter);
        void RemoveStream<T>(EventReference e, IEventStreamWriter<T> streamWriter);
        void RequestStream<T>(EventReference e, T defaultValue = default);
        T ReadStream<T>(EventReference e, T defaultValue = default);
        
        void ResetEventsOf(EventDomain eventDomain, bool notify);
        void ResetAllEvents(bool notify);

        void RegisterEventDomainRunner(IEventDomainRunner eventDomainRunner);
        void UnregisterEventDomainRunner(IEventDomainRunner eventDomainRunner);
        
        void Subscribe(EventReference e, IEventListener listener);
        void Unsubscribe(EventReference e, IEventListener listener);
        
        void Subscribe<T>(EventReference e, IEventListener<T> listener, bool forceNotify = false);
        void Unsubscribe<T>(EventReference e, IEventListener<T> listener);
        
        void Subscribe(EventReference e, Action listener);
        void Unsubscribe(EventReference e, Action listener);
        
        void Subscribe<T>(EventReference e, Action<T> listener);
        void Unsubscribe<T>(EventReference e, Action<T> listener);
        
        void Subscribe<T>(IEventListener<T> listener, bool forceNotify = false);
        void Unsubscribe<T>(IEventListener<T> listener);
        
        void Subscribe<T>(Action<T> listener, bool forceNotify = false);
        void Unsubscribe<T>(Action<T> listener);
    }

}
