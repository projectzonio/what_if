namespace Fixture
{
    public class Alpha
    {
        public int Compute(int x) { return Helper(x) + 1; }
        private int Helper(int x) { return x * 2; }
    }
}
