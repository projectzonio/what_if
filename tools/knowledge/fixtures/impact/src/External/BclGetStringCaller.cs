using System.Text;

namespace Fixtures.External {
    public class BclGetStringCaller {
        public string Decode(byte[] data) {
            return Encoding.UTF8.GetString(data);
        }
    }
}
