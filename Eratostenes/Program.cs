using System;
using System.Linq;

namespace Eratostenes
{
    internal class Program
    {
        public static void Main()
        {
            int limit = 2 * 1000 * 1000;  // Find primes up to 100
            var primes = GetPrimes(limit);

            Console.WriteLine("Primes up to " + limit + ":");
            foreach (var prime in primes)
            {
                Console.Write(prime + " ");
            }
        }

        public static int[] GetPrimes(int limit)
        {
            var sieve = Enumerable.Range(2, limit - 2 + 1).Select(n => (Number: n, IsPrime: true)).ToArray();
            var sieveLength = sieve.Length;

            for (int i = 0; i < sieveLength; i++)
            {
                if (sieve[i].IsPrime)  
                {
                    for (int j = i + sieve[i].Number; j < sieveLength; j += sieve[i].Number)
                    {
                        sieve[j].IsPrime = false;
                    }
                }
            }

            return sieve.Where(x => x.IsPrime)
                .Select(x => x.Number)
                .ToArray();  
        }
    }
}
