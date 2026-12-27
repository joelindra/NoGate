using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace NoGate
{
    // The main Desktop home always keeps its databases, rollouts and project settings.
    // Only Codex's file-backed sign-in moves, as an opaque file on the same volume.
    internal sealed class MainSession
    {
        [DataContract]
        private sealed class State
        {
            [DataMember(IsRequired = true)] public Guid Active;
            [DataMember] public Guid Target;
            [DataMember] public int Step;
            [DataMember] public bool HadOutgoing;
            [DataMember] public bool HadIncoming;
        }

        private readonly string root;
        private readonly string main;
        private readonly string index;
        private readonly Func<Guid, string> profileHome;

        public MainSession(string root, string main, Func<Guid, string> profileHome)
        {
            this.root = root;
            this.main = main;
            this.profileHome = profileHome;
            index = Path.Combine(root, "main-session.json");
        }

        // Two copies of the same checkpoint, never a snapshot of the sign-in itself.
        // A marker prevents using an older mirror during an interrupted journal update.
        private State Read()
        {
            string mirror = index + ".mirror";
            bool writing = File.Exists(index + ".writing");
            if (!File.Exists(index) && !File.Exists(mirror) && !writing) return new State();
            try { return ReadState(index); }
            catch (Exception ex)
            {
                if (writing || !File.Exists(mirror) || !(ex is SerializationException ||
                    ex is InvalidDataException || ex is FileNotFoundException || ex is System.Xml.XmlException)) throw;
                return ReadState(mirror);
            }
        }

        private static State ReadState(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                var state = (State)new DataContractJsonSerializer(typeof(State)).ReadObject(stream);
                if (state == null || state.Step < 0 || state.Step > 3 || (state.Step != 0 && state.Active == state.Target))
                    throw new InvalidDataException("Invalid main-window session record.");
                return state;
            }
        }

        private void Write(State state)
        {
            Directory.CreateDirectory(root);
            string marker = index + ".writing";
            using (var file = new FileStream(marker, FileMode.Create, FileAccess.Write, FileShare.None))
                file.Flush(true);
            WriteState(index, state);
            WriteState(index + ".mirror", state);
            File.Delete(marker);
        }

        private static void WriteState(string path, State state)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(State)).WriteObject(stream, state);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }

        private string Slot(Guid id)
        {
            return id == Guid.Empty ? Path.Combine(root, "default-session") : profileHome(id);
        }

        public Guid Active { get { return Read().Active; } }
        public bool Pending { get { return Read().Step != 0; } }

        public string AccountHome(Guid id)
        {
            var state = Read();
            if (state.Step != 0) throw new IOException("Open an account to finish the interrupted switch.");
            return state.Active == id ? main : Slot(id);
        }

        // Step 3 keeps the original account recoverable until Desktop is verified.
        public void Recover()
        {
            var state = Read();
            if (state.Step == 0) return;
            // Check both parked slots before moving anything. A retry may find
            // the incoming file already returned but the journal still at step 3.
            bool parked = File.Exists(Auth(Slot(state.Active)));
            bool incoming = File.Exists(Auth(Slot(state.Target)));
            bool current = File.Exists(Auth(main));
            if (state.Step >= 2 && parked != state.HadOutgoing) throw Conflict();
            if (state.Step == 1 && ((state.HadIncoming && !incoming) || (state.HadOutgoing ? parked == current : parked || current)))
                throw Conflict();
            if (state.Step >= 2 && incoming && current) throw Conflict();
            if (state.Step == 3)
            {
                // If Desktop removed an expired login, the original can still be restored.
                if (state.HadIncoming && File.Exists(Auth(main))) MoveOnce(main, Slot(state.Target), true);
                state.HadIncoming = File.Exists(Auth(Slot(state.Target)));
                state.Step = 2;
                Write(state);
            }
            if (state.Step == 2)
            {
                if (state.HadIncoming && !File.Exists(Auth(Slot(state.Target))))
                    MoveOnce(main, Slot(state.Target), true);
                state.Step = 1;
                Write(state);
            }
            if (state.HadOutgoing) MoveOnce(Slot(state.Active), main, true);
            else if (File.Exists(Auth(main))) throw Conflict();
            state.Step = 0;
            state.Target = Guid.Empty;
            Write(state);
        }

        public void BeginSwitch(Guid target)
        {
            var state = Read();
            if (state.Step != 0) throw Conflict();
            if (state.Active == target) return;
            string outgoing = Slot(state.Active);
            string incoming = Slot(target);
            foreach (string dir in new[] { main, outgoing, incoming })
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetPathRoot(main), Path.GetPathRoot(dir)))
                    throw new IOException("Single-window mode requires account folders on the same drive.");
                Directory.CreateDirectory(dir);
            }
            if (File.Exists(Auth(outgoing))) throw Conflict();
            state.Target = target;
            state.HadOutgoing = File.Exists(Auth(main));
            state.HadIncoming = File.Exists(Auth(incoming));
            if (!state.HadIncoming) throw new IOException("Sign in before switching accounts.");
            state.Step = 1;
            Write(state);
            MoveOnce(main, outgoing, state.HadOutgoing);
            state.Step = 2;
            Write(state);
            MoveOnce(incoming, main, state.HadIncoming);
            state.Step = 3;
            Write(state);
        }

        public void Commit()
        {
            var state = Read();
            if (state.Step != 3) throw Conflict();
            if (!File.Exists(Auth(main)) || File.Exists(Auth(Slot(state.Target))) ||
                state.HadOutgoing != File.Exists(Auth(Slot(state.Active)))) throw Conflict();
            state.Active = state.Target;
            state.Target = Guid.Empty;
            state.Step = 0;
            Write(state);
        }

        private static string Auth(string dir) { return Path.Combine(dir, "auth.json"); }

        private static IOException Conflict()
        {
            return new IOException("Codex sign-in files changed outside NoGate. The switch stopped to protect both sessions.");
        }

        private static void MoveOnce(string from, string to, bool expected)
        {
            bool source = File.Exists(Auth(from));
            bool destination = File.Exists(Auth(to));
            if (expected ? source == destination : source || destination) throw Conflict();
            if (source) File.Move(Auth(from), Auth(to));
        }
    }
}
