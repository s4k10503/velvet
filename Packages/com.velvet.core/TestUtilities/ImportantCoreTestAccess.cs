using System;
using System.Collections;
using System.Reflection;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// Empties the table <c>StyleArbitraryValueResolver.StripImportant</c> keeps its cores in. Reached by reflection
    /// because production types carry no test-only members.
    /// </summary>
    public static class ImportantCoreTestAccess
    {
        private const string TableFieldName = "s_importantCores";

        /// <exception cref="MissingFieldException">
        /// The table was renamed or removed. A clear that reached nothing would leave a guard against copying an
        /// important class reading a core kept before its window.
        /// </exception>
        // Bypasses: the bound — StripImportant empties the table only once it is full.
        public static void ClearForTest()
        {
            var field = typeof(StyleArbitraryValueResolver).GetField(TableFieldName,
                BindingFlags.Static | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new MissingFieldException(typeof(StyleArbitraryValueResolver).FullName, TableFieldName);
            }
            ((IDictionary)field.GetValue(null)!).Clear();
        }

        /// <summary>
        /// The blocks a warmed <paramref name="once"/> allocates with no core kept from an earlier run, so a core it cuts
        /// is counted.
        /// </summary>
        public static int WarmBlocksWithNoCoreKept(Action once)
        {
            for (var i = 0; i < 64; i++)
            {
                ClearForTest();
                once();
            }
            return GCAllocationProbe.MedianBlocksDuring(ClearForTest, once);
        }
    }
}
