#include <iostream>
#include <string>
extern "C" int echo_poisson_reconstruct(const char*, const char*, int, char*, int, int (*)(), void (*)(const char*));
int main(int argc, char** argv)
{
    try
    {
        if (argc != 4) throw std::runtime_error("Expected input, output and octree depth.");
        char error[2048] = {};
        const int result = echo_poisson_reconstruct(argv[1], argv[2], std::stoi(argv[3]), error, sizeof(error), nullptr,
            [](const char* message) { std::cout << message << std::endl; });
        if (result) std::cerr << error << std::endl;
        return result;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << std::endl;
        return 1;
    }
}
