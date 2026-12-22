using System;

namespace GasPipeSizing.Core
{
    /// <summary>Every kind of container the reader can meet in model space (QA r2 M2). Each one is either read (its blocks
    /// become appliances or Check blocks) or gives a blocking Check row: never a silent skip.</summary>
    public enum Container
    {
        Block, Minsert, NestedBlock, Xref, XrefBlock, XrefMinsert, XrefNotLoaded, XrefInXref, XrefInBlock, TooDeep
    }

    public static class Containers
    {
        /// <summary>Deepest nesting read inside a block; deeper = a blocking Check row.</summary>
        public const int MaxDepth = 8;

        /// <summary>True = read (blocks become BlockIn rows); false = the reader adds the blocking row from Why.</summary>
        public static bool IsRead(Container c)
        {
            switch (c)
            {
                case Container.Block: case Container.Minsert: case Container.NestedBlock: case Container.Xref:
                case Container.XrefBlock: case Container.XrefMinsert: return true;
                default: return false;
            }
        }

        /// <summary>Blocking Check row text for a container that is not read.</summary>
        public static string Why(Container c, string name, string outer)
        {
            switch (c)
            {
                case Container.XrefNotLoaded: return "Xref " + name + " is not loaded: not read (any gas lines or appliances in it are not sized)";
                case Container.XrefInXref: return "Xref " + name + " is attached inside xref " + outer + " (a nested xref): it is not read, so any appliances or gas lines in it are not sized. Attach " + name + " to this drawing directly";
                case Container.XrefInBlock: return "Xref " + name + " is inside block " + outer + ": it is not read, so any appliances or gas lines in it are not sized. Attach it to this drawing directly";
                case Container.TooDeep: return "Block " + outer + " has blocks nested more than " + MaxDepth + " levels deep: the deeper ones are not read. Explode a copy or insert the appliances on their own";
                default: return null;
            }
        }
    }
}
