namespace LGSTrayHID
{
    public readonly struct Hidpp20
    {
        private readonly byte[] _data;

        public Hidpp20(byte[] data)
        {
            this._data = data;
        }

        public static explicit operator byte[](Hidpp20 msg) => msg._data;

        public static implicit operator Hidpp20(byte[] data) => new(data);

        public byte this[int index] => _data[index];

        public int Length => _data.Length;

        /// <summary>
        /// True if this message answers <paramref name="request"/>: same device, feature, function and
        /// software ID. Matching on the feature index alone took answers of other devices on the same
        /// receiver, or late answers to earlier requests (garbage names, serials and battery levels).
        /// </summary>
        public bool IsAnswerTo(Hidpp20 request)
        {
            return Length >= 4 && request.Length >= 4
                && _data[1] == request[1]
                && _data[2] == request[2]
                && _data[3] == request[3];
        }

        public byte GetDeviceIdx()
        {
            return _data[1];
        }

        public byte GetFeatureIndex()
        {
            return _data[2];
        }

        public byte GetFunctionId()
        {
            return (byte)((_data[3] & 0xF0) >> 4);
        }

        public byte GetSoftwareId()
        {
            return (byte)(_data[3] & 0x0F);
        }

        public Span<byte> GetParams()
        {
            return _data.AsSpan(4);
        }

        public byte GetParam(int paramIdx)
        {
            return _data[4 + paramIdx];
        }
    }
}
