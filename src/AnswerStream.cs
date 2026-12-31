using System;
using System.Text;
using System.Windows.Threading;

namespace HuaZhi
{
    // One producer (the HTTP reader), one consumer (the owning window). Never make keyboard,
    // paint or stop events wait behind a separate dispatcher operation for every token.
    sealed class AnswerStream
    {
        readonly StringBuilder pending = new StringBuilder();
        readonly DispatcherTimer timer;
        readonly Action<string> append;
        bool first = true, closed;

        public AnswerStream(Dispatcher ui, Action<string> append)
        {
            this.append = append;
            timer = new DispatcherTimer(DispatcherPriority.Background,ui) { Interval=TimeSpan.FromMilliseconds(16) };
            timer.Tick += delegate { Flush(); };
        }

        public void Write(string part)
        {
            lock (pending)
            {
                if (closed) return;
                bool schedule = pending.Length == 0;
                pending.Append(part);
                if (!schedule) return;
                if (first)
                {
                    first = false;
                    timer.Dispatcher.BeginInvoke(new Action(Flush));
                }
                else timer.Start();
            }
        }

        void Flush() { Drain(false,true); }

        // The UI drains the final batch synchronously before typesetting or stopping. Closing
        // the window discards it. Either way, the worker and already queued ticks become inert.
        public void Close(bool keepText) { Drain(true,keepText); }

        void Drain(bool closing, bool keepText)
        {
            string text;
            lock (pending)
            {
                if (closed) return;
                closed = closing;
                timer.Stop();
                text = keepText ? pending.ToString() : "";
                pending.Clear();
            }
            if (text.Length > 0) append(text);
        }
    }
}
