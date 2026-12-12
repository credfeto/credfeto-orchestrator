using System.Numerics;

namespace Credfeto.Orchestrator.Agents;

// A point on one of the NIST prime curves (y^2 = x^3 - 3x + b mod p) in Jacobian coordinates (x = X/Z^2, y = Y/Z^3),
// Z = 0 being the point at infinity: dbl-2001-b doubling and the textbook Jacobian addition, with the cases it leaves
// out (a point at infinity, adding a point to itself or to its negation) handled first. Nothing here is constant
// time: it only checks public signatures.
internal sealed class SshEcdsaPoint
{
    private readonly BigInteger _p;
    private readonly BigInteger _x;
    private readonly BigInteger _y;
    private readonly BigInteger _z;

    private SshEcdsaPoint(BigInteger x, BigInteger y, BigInteger z, BigInteger p)
    {
        this._x = x;
        this._y = y;
        this._z = z;
        this._p = p;
    }

    public bool IsInfinity => this._z.IsZero;

    public static SshEcdsaPoint FromAffine(BigInteger x, BigInteger y, BigInteger p)
    {
        return new(x: x, y: y, z: BigInteger.One, p: p);
    }

    public BigInteger AffineX()
    {
        BigInteger inverse = BigInteger.ModPow(value: this._z, exponent: this._p - 2, modulus: this._p);

        return this.Mod(this._x * inverse * inverse);
    }

    public SshEcdsaPoint Double()
    {
        BigInteger delta = this.Mod(this._z * this._z);
        BigInteger gamma = this.Mod(this._y * this._y);
        BigInteger beta = this.Mod(this._x * gamma);
        BigInteger alpha = this.Mod(3 * (this._x - delta) * (this._x + delta));
        BigInteger x = this.Mod(alpha * alpha - 8 * beta);
        BigInteger z = this.Mod((this._y + this._z) * (this._y + this._z) - gamma - delta);
        BigInteger y = this.Mod(alpha * (4 * beta - x) - 8 * gamma * gamma);

        return new(x: x, y: y, z: z, p: this._p);
    }

    public SshEcdsaPoint Add(SshEcdsaPoint other)
    {
        if (this.IsInfinity)
        {
            return other;
        }

        if (other.IsInfinity)
        {
            return this;
        }

        BigInteger z1z1 = this.Mod(this._z * this._z);
        BigInteger z2z2 = this.Mod(other._z * other._z);
        BigInteger u1 = this.Mod(this._x * z2z2);
        BigInteger u2 = this.Mod(other._x * z1z1);
        BigInteger s1 = this.Mod(this._y * other._z * z2z2);
        BigInteger s2 = this.Mod(other._y * this._z * z1z1);

        if (u1 == u2)
        {
            return s1 == s2 ? this.Double() : new(x: BigInteger.One, y: BigInteger.One, z: BigInteger.Zero, p: this._p);
        }

        BigInteger h = this.Mod(u2 - u1);
        BigInteger r = this.Mod(s2 - s1);
        BigInteger hh = this.Mod(h * h);
        BigInteger hhh = this.Mod(h * hh);
        BigInteger v = this.Mod(u1 * hh);
        BigInteger x = this.Mod(r * r - hhh - 2 * v);
        BigInteger y = this.Mod(r * (v - x) - s1 * hhh);

        return new(x: x, y: y, z: this.Mod(this._z * other._z * h), p: this._p);
    }

    // Double and add from the lowest bit; the scalar is not negative
    public SshEcdsaPoint Multiply(BigInteger scalar)
    {
        SshEcdsaPoint result = new(x: BigInteger.One, y: BigInteger.One, z: BigInteger.Zero, p: this._p);
        SshEcdsaPoint addend = this;

        while (!scalar.IsZero)
        {
            if (!scalar.IsEven)
            {
                result = result.Add(addend);
            }

            addend = addend.Double();
            scalar >>= 1;
        }

        return result;
    }

    private BigInteger Mod(BigInteger value)
    {
        BigInteger remainder = value % this._p;

        return remainder.Sign < 0 ? remainder + this._p : remainder;
    }
}
