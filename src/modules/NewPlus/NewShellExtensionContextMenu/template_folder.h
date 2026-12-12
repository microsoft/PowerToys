#pragma once

#include "pch.h"
#include <filesystem>
#include <iostream>
#include <string>
#include <vector>
#include <memory>
#include "template_item.h"

namespace newplus
{
    class template_folder
    {
    public:
        template_folder(const std::filesystem::path newplus_template_folder);
        ~template_folder();

        void rescan_template_folder(bool create_if_missing = false);
        static void clear_cache();

        std::filesystem::path template_folder_path;
        std::vector<std::shared_ptr<template_item>> list_of_templates;

        std::shared_ptr<template_item> get_template_item(const size_t index) const;

    protected:
        template_folder();
        void init();
    };

}