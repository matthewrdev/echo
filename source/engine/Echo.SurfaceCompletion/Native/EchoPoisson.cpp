#include "PoissonInputStream.h"
#include "PoissonVertexStream.h"
#include "PoissonFaceStream.h"
#include <cstring>
#include <cstdio>
#include <memory>

extern "C" int echo_poisson_reconstruct(const char* inputPath, const char* outputPath, int depth,
    char* error, int errorCapacity, int (*cancelled)(), void (*progress)(const char*))
{
    try
    {
        if (depth < 5 || depth > 12)
        {
            throw std::runtime_error("Unsupported octree depth.");
        }

        using namespace PoissonRecon;
        PoissonInputStream input(inputPath, cancelled);
        using Algorithm = Reconstructor::Poisson;
        // A zero boundary condition closes the implicit surface inside the
        // padded domain, instead of clipping missing caps at the cube boundary.
        constexpr unsigned int signature = FEMDegreeAndBType<Algorithm::DefaultFEMDegree, BOUNDARY_DIRICHLET>::Signature;
        using Signatures = IsotropicUIntPack<3, signature>;
        Algorithm::SolutionParameters<double> parameters;
        parameters.depth = depth;
        // Leave room for missing curved caps beyond the observed sample bounds.
        parameters.scale = 1.25;
        parameters.pointWeight = 4;
        parameters.alignDir = 2;

        if (progress) progress("Solving screened Poisson surface…");
        std::unique_ptr<Reconstructor::Implicit<double, 3, Signatures>> surface(
            Algorithm::Solver<double, 3, Signatures>::Solve(input, parameters));
        PoissonVertexStream vertices((std::string(outputPath) + ".vertices").c_str());
        PoissonFaceStream faces((std::string(outputPath) + ".faces").c_str());
        Reconstructor::LevelSetExtractionParameters extraction;
        if (cancelled && cancelled()) throw std::runtime_error("Surface completion cancelled.");
        if (progress) progress("Extracting the completed surface…");
        surface->extractLevelSet(vertices, faces, extraction);

        if (cancelled && cancelled()) throw std::runtime_error("Surface completion cancelled.");
        std::ofstream output(outputPath, std::ios::binary);
        const uint32_t magic = 0x4f504345;
        const uint32_t version = 1;
        const uint64_t vertexCount = vertices.size();
        const uint64_t faceCount = faces.size();
        output.write(reinterpret_cast<const char*>(&magic), sizeof(magic));
        output.write(reinterpret_cast<const char*>(&version), sizeof(version));
        output.write(reinterpret_cast<const char*>(&vertexCount), sizeof(vertexCount));
        output.write(reinterpret_cast<const char*>(&faceCount), sizeof(faceCount));
        vertices.copyTo(output);
        faces.copyTo(output);
        output.close();
        if (!output)
        {
            throw std::runtime_error("Failed to write the completed surface.");
        }
        return 0;
    }
    catch (const std::exception& exception)
    {
        if (error && errorCapacity > 0) std::snprintf(error, size_t(errorCapacity), "%s", exception.what());
        return 1;
    }
}
