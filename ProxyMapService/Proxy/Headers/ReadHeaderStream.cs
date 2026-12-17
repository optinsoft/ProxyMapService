using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.Http;

namespace ProxyMapService.Proxy.Headers
{
    public enum ProtocolTypeEnum { Http, Socks4, Socks5, Unknown };

    public class UnknownProtocolException(byte firstByte)
        : Exception($"Unknown protocol. First byte: 0x{firstByte:X2}")
    {
        public byte FirstByte { get; } = firstByte;
    }

    public class ReadHeaderStream : IDisposable
    {
        private static readonly byte[] Delimiter = [0x0d, 0x0a, 0x0d, 0x0a];
        private const int BufferSize = 8192;

        private readonly MemoryStream _memoryStream = new();
        private readonly byte[] _readBuffer = new byte[BufferSize];
        private int _bufferPos = 0;
        private int _totalRead = 0;
        private ProtocolTypeEnum? _protocolType = null;
        private int _delimiterCounter = 0;

        public ProtocolTypeEnum? ProtocolType { 
            get { return _protocolType; } 
            set { _protocolType = value; }
        }

        public byte SocksVersion => _protocolType switch { 
            ProtocolTypeEnum.Socks4 => 0x04,
            ProtocolTypeEnum.Socks5 => 0x05,
            _ => 0
        };

        public int DelimiterCounter { 
            get { return _delimiterCounter; } 
        }

        public async Task<byte[]?> ReadHeaderBytes(CountingStream client, CancellationToken ct)
        {
            client.PauseReadCount();
            try
            {
                if (await ReadByte(client, ct) == null)
                {
                    return null;
                }
                return _protocolType switch
                {
                    ProtocolTypeEnum.Http => await ReadHttpHeaderBytes(client, ct),
                    ProtocolTypeEnum.Socks4 => await ReadSocks4HeaderBytes(client, ct),
                    ProtocolTypeEnum.Socks5 => await ReadSocks5HeaderBytes(client, ct),
                    _ => throw new UnknownProtocolException(_readBuffer[0]),
                };
            }
            finally
            {
                if (_bufferPos > 0)
                {
                    client.OnBytesRead(_bufferPos, _readBuffer, 0);
                    _bufferPos = 0;
                }
                client.ResumeReadCount();
            }
        }

        private async Task<byte?> ReadByte(CountingStream client, CancellationToken ct)
        {
            if (_bufferPos >= BufferSize)
            {
                client.OnBytesRead(_bufferPos, _readBuffer, 0);
                _bufferPos = 0;
            }

            int bytesRead = await client.ReadAsync(_readBuffer.AsMemory(_bufferPos, 1), ct);
            if (bytesRead <= 0) return null;

            _memoryStream.Write(_readBuffer, _bufferPos, bytesRead);

            if (_totalRead == 0 && _protocolType == null)
            {
                _protocolType = _readBuffer[_bufferPos] switch
                {
                    0x04 => ProtocolTypeEnum.Socks4,
                    0x05 => ProtocolTypeEnum.Socks5,
                    _ => HttpParser.IsHttpTokenChar(_readBuffer[_bufferPos])
                        ? ProtocolTypeEnum.Http 
                        : ProtocolTypeEnum.Unknown
                };
            }

            byte byteValue = _readBuffer[_bufferPos];

            if (_protocolType == ProtocolTypeEnum.Http)
            {
                //bugfix: \r\n\r\r\n\r\n
                if (byteValue == Delimiter[_delimiterCounter])
                {
                    _delimiterCounter++;
                }
                else
                {
                    _delimiterCounter = byteValue == Delimiter[0] ? 1 : 0;
                }
            }

            _bufferPos += bytesRead;
            _totalRead += bytesRead;

            return byteValue;
        }

        private async Task<byte[]?> ReadHttpHeaderBytes(CountingStream client, CancellationToken ct)
        {
            while (_delimiterCounter < Delimiter.Length)
            {
                if (await ReadByte(client, ct) == null)
                {
                    break;
                }
            }
            return _delimiterCounter == Delimiter.Length ? _memoryStream.ToArray() : null;
        }

        private async Task<byte[]?> ReadSocks4HeaderBytes(CountingStream client, CancellationToken ct)
        {
            byte? CD = await ReadByte(client, ct);
            if (CD == null)
            {
                return null;
            }
            for (int i = 0; i < 6; i++) {
                if (await ReadByte(client, ct) == null)
                {
                    break;
                }

            }
            if (_totalRead < 8) return null;
            if (CD == 1)
            {
                byte? nullByte;
                do
                {
                    nullByte = await ReadByte(client, ct);
                    if (nullByte == null)
                    {
                        return null;
                    }
                } 
                while (nullByte != 0x0);
            }
            return _memoryStream.ToArray();
        }

        private async Task<byte[]?> ReadSocks5HeaderBytes(CountingStream client, CancellationToken ct)
        {
            byte? NMethods = await ReadByte(client, ct);

            if (NMethods == null)
            {
                return null;
            }

            for (int i = 0; i < (int)NMethods; ++i)
            {
                if (await ReadByte(client, ct) == null)
                {
                    break;
                }
            }

            return _totalRead == (int)NMethods + 2 ? _memoryStream.ToArray() : null;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                _memoryStream.Dispose();
            }
        }
    }
}