#if !NIGHTRACER_RETAIL
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace NightRacer.AgentPort
{
    // RG-124: one raw request on its way through the port. The transport fills Line, the main thread fills Response and sets Done.
    public sealed class AgentSlot
    {
        public readonly string Line;
        public readonly string MailboxId;     // mailbox transport: the <id> of cmd-<id>.json
        public string Response;
        public volatile bool CloseAfter;      // pipe: end the connection after this answer (quit), so no blocking read is left at exit
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public AgentSlot(string line, string mailboxId) { Line = line; MailboxId = mailboxId; }
    }

    public interface IAgentTransport
    {
        string Kind { get; }
        string Endpoint { get; }               // pipe path or mailbox folder
        string Status { get; }                 // last transport error, connections
        void Poll(Action<AgentSlot> enqueue);  // main thread, once per frame (mailbox only; the pipe thread enqueues itself)
        void Reply(AgentSlot slot);            // main thread
        void Stop();
    }

    // Named pipe \\.\pipe\nightracer-agent-<pid>: one client at a time, newline-delimited UTF-8 JSON (one request line -> one answer line).
    // The thread only reads bytes, cuts lines and waits for the main thread's answer; it never touches Unity.
    public sealed class PipeTransport : IAgentTransport
    {
        public const int MaxLineBytes = 64 * 1024;
        public string Kind { get { return "pipe"; } }
        public string Endpoint { get { return @"\\.\pipe\" + name; } }
        public string Status { get { return "connections " + connections + ", requests " + requests + (lastError.Length > 0 ? ", last error " + lastError : ""); } }

        readonly string name;
        readonly Action<AgentSlot> enqueue;
        readonly Thread thread;
        volatile bool stopping;
        volatile NamedPipeServerStream current;
        volatile string lastError = "";
        int connections, requests;

        // The first instance is created on the caller's (main) thread so a PlatformNotSupportedException surfaces here and the caller can fall back.
        public PipeTransport(string pipeName, Action<AgentSlot> enqueue)
        {
            name = pipeName;
            this.enqueue = enqueue;
            current = Create();
            thread = new Thread(Run) { IsBackground = true, Name = "agent-port-pipe" };
            thread.Start();
        }

        NamedPipeServerStream Create() { return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None); }

        void Run()
        {
            int failures = 0;
            while (!stopping)
            {
                NamedPipeServerStream srv = current;
                try
                {
                    if (srv == null) { srv = Create(); current = srv; }
                    srv.WaitForConnection();
                    if (stopping) break;
                    Interlocked.Increment(ref connections);
                    Serve(srv);
                    failures = 0;
                }
                catch (Exception e)
                {
                    if (stopping) break;
                    lastError = e.GetType().Name + ": " + e.Message;
                    if (++failures > 50) break;   // a broken pipe implementation must not spin forever
                    Thread.Sleep(20);
                }
                finally
                {
                    try { if (srv != null) srv.Dispose(); } catch { }
                    current = null;
                }
            }
            if (!stopping) dead = true;   // the main thread switches to the mailbox
        }

        volatile bool dead;
        public bool Dead { get { return dead; } }

        void Serve(Stream s)
        {
            var buf = new byte[4096];
            var line = new MemoryStream();
            while (!stopping)
            {
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) return;   // client closed
                int start = 0;
                for (int i = 0; i < n; i++)
                {
                    if (buf[i] != (byte)'\n') continue;
                    line.Write(buf, start, i - start);
                    start = i + 1;
                    string text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
                    line.SetLength(0);
                    if (text.Trim().Length == 0) continue;
                    if (!Answer(s, text)) return;
                }
                line.Write(buf, start, n - start);
                if (line.Length > MaxLineBytes) { Write(s, JW.Error(0, "", "request line longer than " + MaxLineBytes + " bytes")); return; }
            }
        }

        bool Answer(Stream s, string text)
        {
            Interlocked.Increment(ref requests);
            var slot = new AgentSlot(text, null);
            enqueue(slot);
            while (!slot.Done.WaitOne(250)) if (stopping) return false;
            return Write(s, slot.Response) && !slot.CloseAfter;
        }

        static bool Write(Stream s, string response)
        {
            try
            {
                byte[] b = Encoding.UTF8.GetBytes(response + "\n");
                s.Write(b, 0, b.Length);
                s.Flush();
                return true;
            }
            catch (IOException) { return false; }   // the client went away before the answer
        }

        public void Poll(Action<AgentSlot> enq) { }
        public void Reply(AgentSlot slot) { slot.Done.Set(); }

        // Disposing the server does not unblock a waiting WaitForConnection in the Mono player (RG-124 run 1: the process hung at exit),
        // so a short self-connect wakes the thread, which then sees `stopping` and ends; join up to 1 s.
        public void Stop()
        {
            stopping = true;
            try
            {
                using (var self = new NamedPipeClientStream(".", name, PipeDirection.InOut)) self.Connect(200);
            }
            catch { }   // nobody waiting (thread inside Serve or already gone)
            try { NamedPipeServerStream c = current; if (c != null) c.Dispose(); } catch { }
            try { if (!thread.Join(1000)) StopNote = "pipe thread still alive 1 s after stop"; } catch { }
        }

        public string StopNote = "";
    }

    // Fallback: file mailbox <ReportDir>/agent-port/. The client writes cmd-<id>.json.tmp and renames it to cmd-<id>.json; the player answers
    // res-<id>.json the same way (tmp + rename), so neither side ever reads a half-written file. Polled once per frame on the main thread.
    public sealed class MailboxTransport : IAgentTransport
    {
        static readonly Regex IdRx = new Regex("^cmd-([A-Za-z0-9_-]{1,64})\\.json$");
        public string Kind { get { return "mailbox"; } }
        public string Endpoint { get { return dir; } }
        public string Status { get { return "requests " + requests + (lastError.Length > 0 ? ", last error " + lastError : ""); } }
        readonly string dir;
        int requests;
        string lastError = "";

        public MailboxTransport(string folder) { dir = folder; Directory.CreateDirectory(dir); }

        public void Poll(Action<AgentSlot> enqueue)
        {
            string[] files;
            try { files = Directory.GetFiles(dir, "cmd-*.json"); }
            catch (Exception e) { lastError = e.Message; return; }
            if (files.Length == 0) return;
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string f in files)
            {
                Match m = IdRx.Match(Path.GetFileName(f));
                if (!m.Success) continue;
                // claim first (atomic rename): a request whose file cannot be deleted at once (a scanner holding it) is never executed twice
                string taken = f + ".taken", text;
                try { File.Move(f, taken); }
                catch (Exception e) { lastError = e.Message; continue; }   // held by someone else: next frame
                try
                {
                    var fi = new FileInfo(taken);
                    if (fi.Length > PipeTransport.MaxLineBytes) text = null; else text = File.ReadAllText(taken, Encoding.UTF8);
                }
                catch (Exception e) { lastError = e.Message; text = ""; }
                try { File.Delete(taken); } catch (Exception e) { lastError = e.Message; }
                requests++;
                var slot = new AgentSlot(text ?? "", m.Groups[1].Value);
                if (text == null) { slot.Response = JW.Error(0, "", "request file longer than " + PipeTransport.MaxLineBytes + " bytes"); Reply(slot); continue; }
                enqueue(slot);
            }
        }

        public void Reply(AgentSlot slot)
        {
            try
            {
                string res = Path.Combine(dir, "res-" + slot.MailboxId + ".json"), tmp = res + ".tmp";
                File.WriteAllText(tmp, slot.Response, new UTF8Encoding(false));
                if (File.Exists(res)) File.Delete(res);
                File.Move(tmp, res);
            }
            catch (Exception e) { lastError = e.Message; }
            slot.Done.Set();
        }

        public void Stop() { }
    }
}
#endif
