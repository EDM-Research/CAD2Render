//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Inspired by: https://github.com/lordofduct/spacepuppy-unity-framework/blob/master/SpacepuppyBase/Utils/RandomUtil.cs

public class RandomNumberGenerator
{
    private System.Random rand;

    public RandomNumberGenerator(int seed = 0)
    {
        rand = new System.Random(seed);
    }

    /***
     * gives a random double between ]0-1[
     */
    public double NextDouble()
    {
        return rand.NextDouble();
    }

    /***
     * gives a random float between ]0-1[
     * equivalent to (float)NextDouble()
     */
    public float Next()
    {
        return (float)rand.NextDouble();
    }

    /***
     * randomly returns 1 or -1
     */
    public int RandomSign()
    {
        return Next() < .5 ? 1 : -1;
    }

    /***
     * returns a float in between minNumber and maxNumber
     * range(min, max) == range(max, min)
     */
    public float Range(float minNumber = 0.0f, float maxNumber = 1.0f)
    {
        return this.Next() * (maxNumber - minNumber) + minNumber;
    }

    /***
     * returns an int in the range [min, max[
     * range(min, max) != range(max, min)
     */
    public int IntRange(int low, int high)
    {
        return (int)(rand.NextDouble() * (high - low)) + low;
    }

    /***
     * returns a float in between minAngle and maxAngle (output is same unit as input)
     * equivalent to range(minAngle, maxAngle)
     */
    public float Angle(float minAngle = 0.0f, float maxAngle = 360.0f)
    {
        return this.Next() * (maxAngle - minAngle) + minAngle;
    }


    /***
     * returns a float in between 0 and 2pi
     */
    public float Radian()
    {
        return this.Next() * 2.0f * Mathf.PI;
    }

    public int Poisson(float mean)
    {
        if (float.IsNaN(mean) || float.IsInfinity(mean) || mean < 0f)
            throw new System.ArgumentOutOfRangeException(nameof(mean));

        int result = 0;
        // Independent Poisson counts add to a Poisson count with the summed mean.
        double remaining = mean;
        while (remaining > 0.0)
        {
            double chunk = System.Math.Min(remaining, 20.0);
            double limit = System.Math.Exp(-chunk);
            double product = 1.0;
            int count = -1;
            do
            {
                ++count;
                product *= NextDouble();
            } while (product > limit);
            result = checked(result + count);
            remaining -= chunk;
        }
        return result;
    }


    /***
     * returns a uniform sampled point on the unit sphere
     * (z uniform in [-1, 1]: a uniform polar angle would put too many points near the poles)
     */
    public UnityEngine.Vector3 OnUnitSphere()
    {
        float z = Range(-1.0f, 1.0f);
        float azimuth = Radian();
        float r = Mathf.Sqrt(Mathf.Max(0.0f, 1.0f - z * z));
        return new Vector3(r * Mathf.Cos(azimuth), r * Mathf.Sin(azimuth), z);
    }


    /***
     * returns a uniform random rotation (Shoemake). A random axis with a uniform angle is not uniform: it gives too many
     * rotations close to the identity.
     */
    public UnityEngine.Quaternion Rotation()
    {
        float u1 = Next(), u2 = Radian(), u3 = Radian();
        float a = Mathf.Sqrt(1.0f - u1), b = Mathf.Sqrt(u1);
        return new UnityEngine.Quaternion(a * Mathf.Sin(u2), a * Mathf.Cos(u2), b * Mathf.Sin(u3), b * Mathf.Cos(u3));
    }


}
