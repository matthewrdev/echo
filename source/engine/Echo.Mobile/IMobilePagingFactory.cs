namespace Echo.Mobile;

public interface IMobilePagingFactory
{
    MobilePagingSession Open(string directory);
}
