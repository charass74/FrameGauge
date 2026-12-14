using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;

namespace FrameGauge
{
    // Optional client of the RTSS v2.14+ OSD array. Never open a game process or change an RTSS profile.
    sealed class RtssOsd : IDisposable
    {
        static readonly byte[] Owner=Encoding.ASCII.GetBytes("FrameGauge\0");
        Mutex exclusive;
        bool active;

        public bool TryEnable()
        {
            if (exclusive!=null) return true;
            var mutex=new Mutex(false,@"Local\FrameGauge-RTSS-display");
            try
            {
                if (!mutex.WaitOne(0)) { mutex.Dispose(); return false; }
            }
            catch (AbandonedMutexException) {}
            exclusive=mutex;
            return true;
        }

        internal static unsafe bool Write(MemoryMappedViewAccessor view, string text)
        {
            if (view.Capacity<40 || view.ReadUInt32(0)!=0x52545353) return false;
            uint version=view.ReadUInt32(4);
            if (version<0x2000e || version>=0x30000) return false;
            long stride=view.ReadUInt32(20), baseOffset=view.ReadUInt32(24), count=view.ReadUInt32(28);
            if (count<2 || count>128 || stride<4608 || baseOffset<40 || baseOffset+stride*count>view.Capacity) return false;
            byte[] display=Encoding.ASCII.GetBytes((text??"")+"\0");
            if (display.Length>256) return false;
            byte* raw=null;
            var handle=view.SafeMemoryMappedViewHandle;
            handle.AcquirePointer(ref raw);
            try
            {
                int* busy=(int*)(raw+view.PointerOffset+36);
                if (Interlocked.CompareExchange(ref *busy,1,0)!=0) return false;
                try
                {
                    long owned=0, empty=0;
                    // Slot 0 is reserved. Prefer our existing slot before claiming a free one.
                    for (long i=1; i<count; i++)
                    {
                        long address=baseOffset+i*stride;
                        if (view.ReadByte(address+256)==0) { if (empty==0) empty=address; continue; }
                        int k=0;
                        while (k<Owner.Length && view.ReadByte(address+256+k)==Owner[k]) k++;
                        if (k==Owner.Length) { owned=address; break; }
                    }
                    if (owned==0 && text==null) return true;
                    if (owned==0)
                    {
                        if (empty==0) return false;
                        owned=empty;
                        view.Write(owned,(byte)0);
                        view.WriteArray(owned+256, Owner,0,Owner.Length);
                    }
                    view.WriteArray(owned+512,display,0,display.Length);
                    if (text==null) view.Write(owned+256,(byte)0);
                    Interlocked.Increment(ref *(int*)(raw+view.PointerOffset+32));
                    return true;
                }
                finally { Interlocked.Exchange(ref *busy,0); }
            }
            finally { handle.ReleasePointer(); }
        }

        public bool Send(string text)
        {
            if (exclusive==null) return false;
            if (text==null && !active) return true;
            try
            {
                using (var map=MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2",MemoryMappedFileRights.ReadWrite))
                using (var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.ReadWrite))
                {
                    int attempts=text==null?10:2;
                    for (int i=0;i<attempts;i++)
                    {
                        if (Write(view,text)) { active=text!=null; return true; }
                        Thread.Sleep(1);
                    }
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (ArgumentException) {}
            return false;
        }

        public void Dispose()
        {
            if (exclusive==null) return;
            Send(null);
            exclusive.ReleaseMutex();
            exclusive.Dispose();
            exclusive=null;
        }

        public static void Check(Action<bool,string> require)
        {
            // Test a private layout, not the user's live shared section.
            using (var mem=MemoryMappedFile.CreateNew(null,16384))
            using (var v=mem.CreateViewAccessor())
            {
                v.Write(0,0x52545353); v.Write(4,0x20015);
                v.Write(20,4800); v.Write(24,96); v.Write(28,3);
                v.Write(96+4800+256,(byte)'X');
                const int pos=96+4800*2;
                require(Write(v,"FPS 60") && v.ReadByte(pos+512)=='F' && v.ReadByte(pos+256)=='F',"claim a free RTSS OSD slot");
                require(Write(v,"GPU 1%") && v.ReadByte(pos+512)=='G' && v.ReadInt32(32)==2,"update only owned RTSS text");
                v.Write(36,1);
                require(!Write(v,"FPS 90") && v.ReadInt32(36)==1,"honor RTSS writer lock");
                v.Write(36,0);
                require(Write(v,null) && v.ReadByte(pos+256)==0 && v.ReadByte(pos+512)==0 && v.ReadByte(96+4800+256)=='X',"release RTSS without changing other clients");
                v.Write(28,100);
                require(!Write(v,"bad"),"reject invalid RTSS bounds");
            }
        }
    }
}
