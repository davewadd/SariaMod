namespace SariaMod.SubWorlds
{
    internal static class TrainingDimensionCabinLayout
    {
        // Original tiles, walls and furniture from Tall cabin.TEditSch. Chests start empty.
        internal const string SourceSha256 = "714418F1DB2A2F3E14477B5CE3F20499EBA431F742C88FAFB8155DC76062677D";
        internal static readonly TrainingDimensionSchematic Data = TrainingDimensionSchematic.Decode(
            "H4sIAAAAAAAACu2dz4sbNxTH34y93eI2MR2TlsY9xMSlJQTnUoxbmoJIDksOdSklmCVdQqA57SWhhJBDLoXmDxhmD70v9JBAwT2UHnPIKX9D/4b8ByqSLfu9" +
            "2bHW8vywRtYcYn0y0fhJ+lrznWdZCQDgCwD4AQA4B3Rc8YiOdG+cBIjCKydBRLGP0fckOnauN0ZIKgFczxBSpGgmpAhjH6MlLeIeK+kNrJwG3MMIcBVjCDeE" +
            "kPoLlkIi2Meof98YQQDXU8i1dX+EYxSW+1LR91WMsAH3MAJcLQ9HWuXMmpDMcaDRFZyHcVUtwhjCDceUA4bdPtoSppTDtWhJzCMTAVuiDW6CpxDBgaKQ6GoP" +
            "nuQZQW4+3MmKOYdJ7NIwuvRSJxQXZxmtmzmgyaz1amZISmvgKuWcLo2amze+UWlCylROot5oA+WcaFGvqyQLi9WVRkh78EQIKVLshcQtUo4e9yrXVeZH0rZ5" +
            "g1s5I+VXTleLm81InAqpsvlq5IW0tpDKVk7XRFfdjYRUnq5GXkirhZTfIXeLw72N8Ei+zC8VDo6kU1kgL863eyGhg/RVqcppypdVA8pNJhn9pY5A5L2JkKIl" +
            "XtDWNdLVyPUZSZ+BHGmzH6mevAR/o26/dQne4FHQn+V0jO7Ll8XZ+3SiSOT77i1RnEXYx5i6chsADhqLS12Ekwa68kX4k+K/GFN1ubmuHM5PxrRFRsrhtCeF" +
            "VCKsnDcUdWczhBRRISEUQoqokAiKr890QjqkQkJXFkKKqJAQpupyc3/lcEIyRnA2A5kppIQirIcdGMLdQI3CzQ4AxQOMRldmObCyqEauC0mPQ0xlZrZ5DkzJ" +
            "m9OzM4+UwGU8jSSVB5nZk5kf5yYcWTL6vP5C6gHAP0ECjXVGvwOHcDeYY3jTEnlzEyG5hzEmuJpq/hgO4H5DDdlgDIcUjyk+x9iGCP5qLpBru30CbxsLDAcT" +
            "+I/iO4wpIY1zBGn0vm1ti9RnQR6h+0LSrwxh9FYuxugxHSOCxxSfYxTd/nrZ7RF8iwclgu/pkL1tRHRACb7DmCGkxxsGafS+bZMWsV16amvCUdm2NpmRsrXJ" +
            "EoWtTbZktrceVYzJxflqiKmeZpvbgfpb2yn08WIeS0af75iQvNlGhy3K0QtpnMPH6r1oGwAb15qYbfBme52vSKBQsx1pvagYlNdUSDUw2yTmjc12cN4PB3gd" +
            "MJXZZq7bWjuj4naIwXmPdCRfErrYI/VhT1YEWYvMNncdtyWkC/IFKQcA3VNmiz0Shd5so8MW5ZRntnvUXaeU0y7ObBvV5SaPAGMA2sCIYp/iEOOuzUgxggbc" +
            "q6PZnpjUNYpqDEAbGFHsUxxi1JvtmKIlYuA50Hlby6yMyn/7D5VYJr1hZvXPbDuPQ0y2jlHHLyOpRAwFCmlS2iqLPD62k8Nsp4LsaZ8IvNlGxznuWp/ZnpS2" +
            "yiKPj+3kMNuVBcl2aRnJLthaO6OKEdR0qa2+CUNMtnokVsPMduqbKW6HGLzZBr9me9tScS+zPS5urYse2yZG3fnH/xjB2RRrHTPb4xxBGgvp9YbLSCwZfe7N" +
            "NhoUB8w2t0MMBW79x50z25bgMKsnbRMDr8ojWTIonKLPbKPDFuXohdQrzTBbktnmtEUFpt+HtCctGV9eiWU6u4ykPMM83uHMdk1T2XpkrueQ7YyK2zH6O+6R" +
            "WA0z25aML/dC8mZ729pw3myP/W4kFihHn9mO6mC2a7EbCbdjovBmGx3ebOPesEVI7pltbgd6s42O6rf+k4ff+o/jUbBlkjHySEN80m/9B4Vt/efeD9liBH7r" +
            "P7/1Hzo2F5Lf+s+GNdt7Lq68HWKy1ccyb7YrEYPzQuqY/EDSyMZz/9S2qXL0QhoXt8+2fkAnVe1GYrT799gvI1ktFffM9qRuy0jce2rbhQUbdkYVI6jp8qRT" +
            "TLau2W7KF5d2I4lXY01/aSuEFCmyVUg9raGq45rtU9d3aK/MbHNtt2/LbPf8biQFKceb7UYlZtuSiYKXhs7bWmZlVLumK26H36jjmm22Y8pJYQsAfnpvTuFt" +
            "S5TDc5jtbWW2W1k9uarbuXMomv9w2Xz3MttcO/oF7rPdoj25i0J6SoXkVma7sn22W7QnHbM9jTO/pWWu29paRMVW4xbz3nrlcHOLuHVTxF0x25vVZVXpKo9y" +
            "uJVCsjOz3TPx7QX2JCtNVwUqh2tjrkVme1za1n95fgHKSvtI5tEV0ypH84UgGCKr4TISO/cnZEWPUaLFNXUV5w5jTWQW2MtKzHaXmu0uNdvdGTI7Yi5p+Qp4" +
            "IQWb9+Squ0aX4uwsy6o7pXUX2IFDeBZM5yZ/7tweAezPz/bhWfAKLu8vBKzDA4yzMKa0RbPQmnB0DQA+CwM6Ewb0v5qdVi4kB5BljX5An+kW3c7VWSykQP3j" +
            "FkTwYF/949s/y2T1lNb9TUklEx9RfLURtqAPD/anNCW1EPA18UeYimqqznohoaNIIa2JXYliBH+lQnq4FNJLAPijOVdOOHgJEcaUkA4BYNScayMcHEJEsU9x" +
            "iHEWxlSFMbvyCxWzmAlb4QvoiqkwvCl83ZegJsaBFxI6FlKRw3sesuIel0R2+vf9BAvpKRXSyybCCGOGkO4szwoh3cHYpzjEOAtjqsLQ32HbAPCNF1JKOQUI" +
            "qUD8pYbIKH4KAO+LxzdBQqAfisIHACDukLJwQxTEX8tTQpcfqcLHqiC7WhQ+V4WvVOFrVfhOFW6pglwhKuygrC4KMgxRkO8uCrK6KMjqoiCrf6LCEAUZhijI" +
            "UEVBvruYgxeLUP8H6UwvIcW3AAA=");
    }
}
