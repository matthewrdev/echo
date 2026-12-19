#include <iostream>
#include <string>
int reconstructWithBudget(unsigned int, const char*, const char*, int, char*, int, int (*)(), void (*)(const char*));
int main(int argc, char** argv)
{
    try
    {
        if (argc != 4 && argc != 5) throw std::runtime_error("Expected input, output and octree depth.");
        const int workers = argc == 5 ? std::stoi(argv[4]) : 1;
        if (workers < 1 || workers > 8) throw std::runtime_error("Expected 1 to 8 workers.");
        char error[2048] = {};
        const int result = reconstructWithBudget(workers, argv[1], argv[2], std::stoi(argv[3]), error, sizeof(error), nullptr,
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
